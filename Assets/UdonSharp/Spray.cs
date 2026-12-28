using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class Spray : UdonSharpBehaviour
{
	[UdonSynced] private Color color = Color.white;
	[SerializeField] private GameObject colorPicker;
	[SerializeField] private Material colorPickerMaterial;
	[SerializeField] private Material colorNeonMaterial;
	[SerializeField] private GameObject colorPick;
	[SerializeField] private Material colorPickMaterial;
	[SerializeField] private Material sprayMaterial;
	[SerializeField] private Transform colorPalette;
	[SerializeField] private GameObject paletteExem;
	[SerializeField] private GameObject paletteExemBlack;
	// What the menu has made. x is the radius of a drop as a part of dist, y is the angle in the zone: more than 0
	// makes a part of the drops smaller, less than 0 paler. z is the softness, for a snowflake it is the pattern.
	// w is 0 for the gradient, else the number of the figure from 1, plus 8 for its second mode
	[UdonSynced] private Vector4 style = new Vector4(0, 0, 1, 0);
	// how wide the cone is, 1 is 28 degrees
	[UdonSynced] private float width = 1;
	[SerializeField] private VRCPickup pickup;
	[SerializeField] private Transform sprayHead;
	[UdonSynced] private float size = 0.025f;

	// The menu of the drops, the same one for all the sprays
	[SerializeField] private Transform menu;
	[SerializeField] private Material menuMaterial;

	// How far behind the painter the others see the paint. Has to be close to the lag of the spray itself
	[SerializeField] private float delay = 0.3f;

	// the pose of the paint cone now, in the space of the canvas, angles are in radians
	[System.NonSerialized] public Vector3 conePos;
	[System.NonSerialized] public Vector3 coneRot;
	// the color of the spray, alpha is the power of the paint now
	[System.NonSerialized] public Color paint = Color.clear;
	// what my stencil camera sees now: its place and the number of the shot, then its euler angles and a half of the view in radians
	[System.NonSerialized] public Vector4 shotPos;
	[System.NonSerialized] public Vector4 shotRot;
	private Vector3 lastHit;

	// given by Graffiti
	[System.NonSerialized] public Graffiti system;
	[System.NonSerialized] public int index;
	[System.NonSerialized] public Vector4[][] canvas;
	[System.NonSerialized] public Vector4[][] preview;
	[System.NonSerialized] public Camera[] slotCameras;
	[System.NonSerialized] public Camera[] handCameras;

	// Every frame of the painter is a point. He sends all of them in packs and the others repeat his strokes
	// frame by frame. He rounds a point for the network and paints from the rounded one too,
	// so everybody paints exactly the same. A point lives in the ring by its number
	private const int ring = 512;
	private const int mask = 511;
	private const int pointSize = 7;
	private const int maxPack = 8;
	// how many pieces can be painted in one frame by all the sprays together
	private const int slots = 16;
	// all the durations are in ticks, 1/30 of a second
	private const float rate = 30;
	// more than 100 points per second do not fit in the network, so very short frames are joined
	private const float minStep = 0.3f;
	private const float packStep = 2;
	private int[] numbers = new int[ring];
	private Vector4[] points = new Vector4[ring]; // w is the trigger
	private Vector4[] angles = new Vector4[ring];
	private float[] steps = new float[ring]; // the time from the previous point
	private Vector3[] hits = new Vector3[ring];
	private bool[] starts = new bool[ring];
	private int[] strokes = new int[ring];
	// the shot of my stencil camera in the frame of this point
	private Vector4[] shotPoses = new Vector4[ring];
	private Vector4[] shotTurns = new Vector4[ring];
	// what does not change during a stroke
	private const int strokeMask = 15;
	private Vector4[] strokeColors = new Vector4[strokeMask + 1];
	private float[] strokeDists = new float[strokeMask + 1];
	private Vector4[] strokeStyles = new Vector4[strokeMask + 1];
	private float[] strokeWidths = new float[strokeMask + 1];
	private int stroke;

	// the newest point, the last one that has been played and the last one that is already on the canvas
	private int newest;
	private int head;
	private int drawn;

	// my own stroke
	private bool mine;
	private bool active;
	// my first point, everything before it is of the previous painter
	private int myFirst;
	// A headset gives the hand not where it is but where it will be when the frame is shown. If frames are lost, one frame
	// is shown for one refresh of the screen and the next one for two, but deltaTime is the same for both of them:
	// the hand almost stands, then jumps. So my points wait here for the next two to get the right time and place.
	// The first ones are already in the ring, they are the neighbours for the waiting ones
	private const int maxRaw = 12;
	private const int waiting = 2;
	// a resting hand trembles in 3 mm on the wall, there it keeps its own time
	private const float still = 0.003f;
	private int rawCount;
	private int rawDone;
	private Vector4[] rawPoints = new Vector4[maxRaw];
	private Vector3[] rawAngles = new Vector3[maxRaw];
	private float[] rawSteps = new float[maxRaw];
	private bool[] rawStarts = new bool[maxRaw];
	private bool[] rawUneven = new bool[maxRaw];
	// this frame was shown for a wrong time
	private bool uneven;
	// In such a frame the pickup gets the place of the hand about three quarters of a frame later than its angle
	private const float placeDelay = 0.75f;
	private Vector3 lastTurn;

	// VRChat holds a pickup by the hand of the last frame, and then turns and moves it once more together with the avatar.
	// Only a frame with two steps of the physics has no extra move, the second step repairs it.
	// This is the pose of the spray without that extra move
	private Vector3 itemPos;
	private Quaternion itemRot = Quaternion.identity;
	private Vector3 lastBodyPos;
	private Quaternion lastBodyRot;
	private Vector3 lastOriginPos;
	private Quaternion lastOriginRot;
	// the models of the spray, they stand where the paint comes from and not where the pickup is
	private Transform can;
	private Vector3 canPos;
	private Quaternion canRot;
	private Vector3 headPos;
	private Quaternion headRot;
	private bool modelsMoved;
	private Vector3[] rawHits = new Vector3[maxRaw];
	private Vector4[] rawShotPoses = new Vector4[maxRaw];
	private Vector4[] rawShotTurns = new Vector4[maxRaw];
	// a point was made in this frame
	private bool fresh;
	private float trigger;
	private float sincePoint;
	private float sincePack;
	private float physicsTime;
	private ushort[] packet = new ushort[maxPack * pointSize];
	private float[] brush;
	private float[] noBrush = new float[0];
	private int packed;

	// playing of another painter: the time after the head, the time of all the points after it, how long nothing comes
	private float played;
	private float queued;
	private float silence;

	private Color sentColor;
	private Vector4 sentStyle;
	private float sentWidth;
	private float sentSize;
	private float nextSync;

	// the reach of the paint is 0.75 of the height of the eyes, the scale of the spray is 0.025 of it, see Hold()
	public float dist => pickup.transform.localScale.x * 30;
	public float coneWidth => width;
	// 0 is the gradient
	public float figure => style.w;
	public bool isCurrentRight => pickup.IsHeld && pickup.currentPlayer == localPlayer && pickup.currentHand == VRC_Pickup.PickupHand.Right;
	public bool isCurrentLeft => pickup.IsHeld && pickup.currentPlayer == localPlayer && pickup.currentHand == VRC_Pickup.PickupHand.Left;

	// The radius of the center of the menu, the panel itself is 1. The figures begin further
	private const float hub = 0.305f;
	private const float ringStart = 0.39f;
	// a half of the empty place between two figures
	private const float gap = 0.05f;
	// nothing changes near the middle of a zone, then the effect grows up to the last angle
	private const float stableAngle = 4;
	// the radius of the ring of the cursor, it stops when it touches a line
	private const float cursorRing = 0.04f;
	// the size grows between these two distances
	private const float sizeStart = ringStart + cursorRing;
	private const float sizeEnd = 1 - cursorRing;
	// How far the stick is pushed to open a menu and how close to the middle it returns to close it
	[SerializeField] private float menuPush = 0.4f;
	[SerializeField] private float menuClose = 0.04f;
	private float lookSide;
	private float lookUp;
	private bool menuOpen;
	private bool menuPressed;
	// the trigger was pressed in the center and is still held
	private bool coneHeld;
	// the turn of the hand while the cone is held, in degrees. It goes behind 0 and 360, the cone does not
	private bool coneTurning;
	private float coneTurn;
	// -1 is the beginning, 1 is the end, 0 is between them
	private int coneEnd;
	private int depthEnd;
	// how strong the controller answers
	private const float zoneForce = 1;
	private const float modeForce = 0.6f;
	private const float stopForce = 0.3f;
	// where the row of the samples begins: the nearest one, the softest
	private Vector3 menuOrigin;
	private float menuRow;
	// where the cursor was left
	private Vector2 menuPoint;
	// -1 is the gradient, then the figures clockwise from the top
	private int zone = -1;
	private int modes;
	// one for the center and all the figures: the hand can not jump to another depth
	private float softness = 1;
	private float cone = 0.6f;

	private VRCPlayerApi localPlayer;
	[SerializeField]
	private Ruler currentRuler;

	private void Start()
	{
		color = sprayMaterial.GetColor("_Color");
		color.a = 0;
		conePos = sprayHead.position + Vector3.down * 20;
		localPlayer = Networking.LocalPlayer;
		can = pickup.transform.Find("Spray");
		canPos = can.localPosition;
		canRot = can.localRotation;
		headPos = sprayHead.localPosition;
		headRot = sprayHead.localRotation;
		pickup.transform.localScale = Vector3.one * size;
		if (!localPlayer.IsUserInVR()) pickup.enabled = false;
	}

	private void Update()
	{
		var fromPos = conePos;
		var fromRot = coneRot;
		bool wasMine = mine;
		bool held = pickup.IsHeld;
		mine = held && pickup.currentPlayer == localPlayer;
		trigger = 0;

		if (held)
		{
			itemPos = pickup.transform.position;
			itemRot = pickup.transform.rotation;
			if (mine && localPlayer.IsUserInVR()) Straighten(wasMine);
			Hold();
		}
		else pickup.pickupable = true;
		if (!mine && modelsMoved)
		{
			modelsMoved = false;
			can.localPosition = canPos;
			can.localRotation = canRot;
			sprayHead.localPosition = headPos;
			sprayHead.localRotation = headRot;
		}

		// a freeze must not paint a long line
		float step = Mathf.Clamp(Time.deltaTime, 0.001f, 0.3f) * rate;
		float physicsStep = Mathf.Min(Time.fixedTime - physicsTime, 0.3f) * rate;
		physicsTime = Time.fixedTime;
		if (mine)
		{
			if (!wasMine)
			{
				fromPos = conePos;
				fromRot = coneRot;
				sincePoint = 0;
				silence = 0;
				myFirst = newest + 1;
			}
			fresh = false;
			trigger = Control();
			// a resting trigger may tremble near zero
			if (trigger < 0.01f) trigger = 0;
			// A walking player is moved by the physics: two steps in one frame, none in the next one.
			// So the time has to be of the physics too, or the paint gets dark and bright spots
			if (localPlayer.GetVelocity().sqrMagnitude > 0.01f) step = physicsStep;
			// the physics makes one step for every refresh of the screen
			float refresh = Time.fixedDeltaTime * rate;
			bool wasUneven = uneven;
			uneven = step > refresh * 1.25f || step > refresh * 0.8f && Mathf.Abs(physicsStep - refresh) > refresh * 0.1f;
			var newTurn = coneRot;
			if (wasMine && (uneven || wasUneven))
			{
				coneRot = LerpAngles(coneRot, lastTurn, placeDelay);
				// the nozzle stays where it is
				conePos += (Forward(newTurn) - Forward(coneRot)) * 0.07f;
			}
			lastTurn = newTurn;
			Record(step, fromPos, fromRot);
			paint = color;
			paint.a = trigger * trigger;
			Sync();
		}
		else
		{
			if (menuOpen) CloseMenu();
			if (active)
			{
				// the spray was dropped in the middle of a stroke
				AddRaw(fromPos, fromRot, 0, sincePoint + step, false);
				CleanRaw();
				head = newest;
			}
			Play(step);
		}
		Shoot();
	}

	// The stick moves the origin of the playspace too, and this part has to stay, or the spray falls behind a walking player.
	// The origin stands still when the player moves for real, and the hand already has that motion, so that part is taken away
	private void Straighten(bool hasLast)
	{
		var body = localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.AvatarRoot);
		var origin = localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Origin);
		if (hasLast && Time.fixedTime - physicsTime < Time.fixedDeltaTime * 1.5f)
		{
			var back = lastBodyRot * Quaternion.Inverse(body.rotation);
			var stick = origin.rotation * Quaternion.Inverse(lastOriginRot);
			itemPos = back * (itemPos - body.position) + lastBodyPos;
			itemPos = stick * (itemPos - lastOriginPos) + origin.position;
			itemRot = stick * back * itemRot;
		}
		lastBodyPos = body.position;
		lastBodyRot = body.rotation;
		lastOriginPos = origin.position;
		lastOriginRot = origin.rotation;
	}

	private void Hold()
	{
		var hand = pickup.transform;
		var scale = pickup.currentPlayer.GetAvatarEyeHeightAsMeters() * 0.025f;
		hand.localScale = Vector3.one * scale;

		var forward = itemRot * Vector3.forward;
		var poss = itemPos + scale * forward * 0.2f + scale * (itemRot * Vector3.up) * 2.06f;
		if (!active && currentRuler != null) currentRuler.SetPosition(poss);
		var head = currentRuler != null ? currentRuler.GetPosition(poss) : poss;
		sprayHead.position = head;
		pickup.AutoHold = localPlayer.IsUserInVR() ? VRC_Pickup.AutoHoldMode.No : VRC_Pickup.AutoHoldMode.Yes;

		if (!mine)
		{
			if (Networking.IsOwner(gameObject))
				Networking.SetOwner(pickup.currentPlayer, gameObject);
			pickup.pickupable = false;
			return;
		}

		sprayHead.rotation = itemRot * headRot;
		can.SetPositionAndRotation(itemPos + itemRot * canPos * scale, itemRot * canRot);
		modelsMoved = true;
		conePos = head + Vector3.down * 20 - forward * 0.07f;
		coneRot = itemRot.eulerAngles * Mathf.Deg2Rad;
		size = scale;
	}

	// The color, the style and the size of the spray itself. The paint goes by events
	private void Sync()
	{
		if (Time.time < nextSync) return;
		if (color == sentColor && style == sentStyle && width == sentWidth && size == sentSize) return;
		sentColor = color;
		sentStyle = style;
		sentWidth = width;
		sentSize = size;
		nextSync = Time.time + 0.1f;
		RequestSerialization();
	}

	private void Record(float step, Vector3 fromPos, Vector3 fromRot)
	{
		sincePoint += step;
		sincePack += step;
		if (!active)
		{
			if (trigger == 0) return;
			// the stroke begins in the last frame, the time before it is a pause
			AddRaw(fromPos, fromRot, 0, sincePoint - step, true);
			sincePoint = step;
		}
		if (trigger > 0 && sincePoint < minStep) return;
		// zero ends the stroke
		AddRaw(conePos, coneRot, trigger, Mathf.Max(sincePoint, 0.01f), false);
		sincePoint = 0;
	}

	private Vector3 LerpAngles(Vector3 a, Vector3 b, float t)
	{
		a.x += (Mathf.Repeat(b.x - a.x + Mathf.PI, Mathf.PI * 2) - Mathf.PI) * t;
		a.y += (Mathf.Repeat(b.y - a.y + Mathf.PI, Mathf.PI * 2) - Mathf.PI) * t;
		return a;
	}

	private ushort Round(float value, float max)
	{
		return (ushort)Mathf.RoundToInt(Mathf.Clamp01(value) * max);
	}

	private void AddRaw(Vector3 pos, Vector3 rot, float power, float step, bool start)
	{
		if (start)
		{
			var c = color;
			brush = new float[] { c.r, c.g, c.b, dist, style.x, style.y, style.z, style.w, width };
			AddBrush(brush);
			sincePack = 0;
		}
		int i = rawCount++;
		Vector4 point = pos;
		point.w = power;
		rawPoints[i] = point;
		rawAngles[i] = rot;
		rawSteps[i] = step;
		rawStarts[i] = start;
		rawUneven[i] = uneven;
		rawHits[i] = Hit(pos, Forward(rot), dist);
		fresh = true;
		active = start || power > 0;
	}

	// Gives the points that have waited enough to the ring and to the network
	private void CleanRaw()
	{
		if (rawCount == 0) return;

		while (rawDone < rawCount && (!active || rawDone + waiting < rawCount))
		{
			AddMine(rawDone, SmoothStep(rawDone));
			rawDone++;
		}

		if (!active)
		{
			rawCount = 0;
			rawDone = 0;
			return;
		}
		// three old ones are enough
		int extra = rawDone - 3;
		if (extra <= 0) return;
		for (int i = extra; i < rawCount; i++) MoveRaw(i, i - extra);
		rawCount -= extra;
		rawDone -= extra;
	}

	private void MoveRaw(int from, int to)
	{
		rawPoints[to] = rawPoints[from];
		rawAngles[to] = rawAngles[from];
		rawSteps[to] = rawSteps[from];
		rawStarts[to] = rawStarts[from];
		rawUneven[to] = rawUneven[from];
		rawHits[to] = rawHits[from];
		rawShotPoses[to] = rawShotPoses[from];
		rawShotTurns[to] = rawShotTurns[from];
	}

	// The time of a frame does not fit the time of the hand in it. The way does: the speed of a hand
	// can not change much in a few frames, so they share their time by the way of each one
	private float SmoothStep(int at)
	{
		if (rawStarts[at]) return rawSteps[at];
		float time = 0;
		float way = 0;
		float own = 0;
		for (int i = Mathf.Max(at - 2, 1); i <= at + 2 && i < rawCount; i++)
		{
			if (rawStarts[i])
			{
				time = 0;
				way = 0;
				continue;
			}
			float length = RawLength(i);
			if (i == at) own = length;
			time += rawSteps[i];
			way += length;
		}
		return time * own / way;
	}

	// Even frames give a right hand, there is nothing to repair
	private bool CanSmooth(int i)
	{
		if (i < 2 || i + 2 >= rawCount || rawStarts[i] || rawStarts[i - 1]) return false;
		return rawUneven[i - 1] || rawUneven[i] || rawUneven[i + 1];
	}

	private float RawLength(int i)
	{
		return (rawHits[i] - rawHits[i - 1]).magnitude + still;
	}

	// How much the point at the time t gives to the cubic curve at the time 0, the others are its other points
	private float CurveWeight(float t, float t1, float t2, float t3)
	{
		return -t1 * t2 * t3 / ((t - t1) * (t - t2) * (t - t3));
	}

	// the shortest turn from a to b
	private Vector3 Turned(Vector3 a, Vector3 b)
	{
		return new Vector3(Mathf.Repeat(b.x - a.x + Mathf.PI, Mathf.PI * 2) - Mathf.PI, Mathf.Repeat(b.y - a.y + Mathf.PI, Mathf.PI * 2) - Mathf.PI, 0);
	}

	private void AddMine(int raw, float step)
	{
		Vector3 pos = rawPoints[raw];
		var rot = rawAngles[raw];
		if (CanSmooth(raw))
		{
			// a half of the way to the curve through the neighbours, their time is the way between them
			float after = RawLength(raw + 1);
			float before = -RawLength(raw);
			float after2 = after + RawLength(raw + 2);
			float before2 = before - RawLength(raw - 1);
			float a = 0.5f * CurveWeight(before2, before, after, after2);
			float b = 0.5f * CurveWeight(before, before2, after, after2);
			float c = 0.5f * CurveWeight(after, before2, before, after2);
			float d = 0.5f * CurveWeight(after2, before2, before, after);
			Vector3 p = rawPoints[raw - 2];
			var move = (p - pos) * a;
			p = rawPoints[raw - 1];
			move += (p - pos) * b;
			p = rawPoints[raw + 1];
			move += (p - pos) * c;
			p = rawPoints[raw + 2];
			move += (p - pos) * d;
			var turned = Turned(rot, rawAngles[raw - 2]) * a + Turned(rot, rawAngles[raw - 1]) * b + Turned(rot, rawAngles[raw + 1]) * c + Turned(rot, rawAngles[raw + 2]) * d;
			pos += move;
			rot += turned;
		}
		bool start = rawStarts[raw];

		// 24 meters around the canvas with a step of 0.4 mm, up to half a second
		int i = packed * pointSize;
		packet[i] = Round((pos.x + 12) / 24, 65535);
		packet[i + 1] = Round((pos.y + 7.5f) / 24, 65535);
		packet[i + 2] = Round((pos.z + 24) / 24, 65535);
		packet[i + 3] = Round(Mathf.Repeat(rot.x / (Mathf.PI * 2), 1), 65535);
		packet[i + 4] = Round(Mathf.Repeat(rot.y / (Mathf.PI * 2), 1), 65535);
		int last = Mathf.RoundToInt(rawPoints[raw].w * 32767);
		packet[i + 5] = (ushort)(start ? 32768 : last);
		packet[i + 6] = Round(step / 15, 65535);
		AddPoint(newest + 1, packet, i);
		shotPoses[newest & mask] = rawShotPoses[raw];
		shotTurns[newest & mask] = rawShotTurns[raw];
		packed++;

		if ((start || last > 0) && packed < maxPack && sincePack < packStep) return;

		var data = new ushort[packed * pointSize];
		System.Array.Copy(packet, data, data.Length);
		SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(Points), newest - packed + 1, data, brush);
		brush = noBrush;
		packed = 0;
		sincePack = 0;
	}

	private void AddBrush(float[] values)
	{
		stroke = (stroke + 1) & strokeMask;
		strokeColors[stroke] = new Vector4(values[0], values[1], values[2], 1);
		strokeDists[stroke] = values[3];
		strokeStyles[stroke] = new Vector4(values[4], values[5], values[6], values[7]);
		strokeWidths[stroke] = values[8];
	}

	private void AddPoint(int at, ushort[] data, int i)
	{
		int n = at & mask;
		int last = data[i + 5];
		var pos = new Vector4(data[i] * (24 / 65535f) - 12, data[i + 1] * (24 / 65535f) - 7.5f, data[i + 2] * (24 / 65535f) - 24, (last & 32767) / 32767f);
		var rot = new Vector4(data[i + 3] * (Mathf.PI * 2 / 65535f), data[i + 4] * (Mathf.PI * 2 / 65535f), 0, 0);
		hits[n] = Hit(pos, Forward(rot), strokeDists[stroke]);
		Store(at, pos, rot, data[i + 6] * (15 / 65535f), last >= 32768);
	}

	private void Store(int at, Vector4 pos, Vector4 rot, float step, bool start)
	{
		int n = at & mask;
		numbers[n] = at;
		steps[n] = step;
		points[n] = pos;
		angles[n] = rot;
		starts[n] = start;
		strokes[n] = stroke;
		newest = at;
	}

	private Vector3 Forward(Vector3 rot)
	{
		return Quaternion.Euler(rot.x * Mathf.Rad2Deg, rot.y * Mathf.Rad2Deg, 0) * Vector3.forward;
	}

	// Where the center of the spray hits the wall
	private Vector3 Hit(Vector3 pos, Vector3 forward, float dist)
	{
		return pos + forward * (forward.z > 0.05f ? Mathf.Min(-pos.z / forward.z, dist * 4) : dist * 2);
	}

	// Points of another player. brush is not empty only in the first packet of a stroke
	[NetworkCallable(60)]
	public void Points(int first, ushort[] data, float[] brush)
	{
		if (mine) return;
		bool far = first <= newest || first > newest + ring / 2;
		bool idle = drawn >= newest;
		if (brush.Length > 0)
		{
			AddBrush(brush);
			if (far || idle)
			{
				newest = first - 1;
				head = newest;
				drawn = newest;
				idle = true;
				queued = 0;
			}
		}
		// the beginning of this stroke was not here
		else if (far || newest == 0) return;

		int count = data.Length / pointSize;
		for (int i = 0; i < count; i++)
		{
			AddPoint(first + i, data, i * pointSize);
			queued += steps[newest & mask];
		}
		silence = 0;
		if (brush.Length > 0 && idle)
		{
			// the pause before the stroke is not interesting anymore, it begins after the delay
			queued -= steps[first & mask];
			steps[first & mask] = 0;
			played = queued - delay * rate;
		}
	}

	// Repeats another painter frame by frame
	private void Play(float step)
	{
		paint.a = 0;
		if (drawn >= newest) return;
		silence += step;

		// packets come unevenly, so the speed changes a little to keep the delay
		float late = queued - played - delay * rate;
		bool ended = points[newest & mask].w == 0 && !starts[newest & mask];
		if (late > 15) played += late;
		else if (late > 0 || !ended) step *= 1 + Mathf.Clamp(late * 0.03f, -0.1f, 0.2f);
		played += step;
		while (head < newest && played >= steps[(head + 1) & mask])
		{
			head++;
			played -= steps[head & mask];
			queued -= steps[head & mask];
		}
		if (head == newest) played = Mathf.Min(played, 0);

		// not started yet: wait at the first point
		int a = head > drawn || Has(head) ? head : head + 1;
		if (!Has(a)) return;
		int n = a & mask;
		conePos = points[n];
		coneRot = angles[n];
		float power = points[n].w;
		if (a == head && Joined(a + 1))
		{
			n = (a + 1) & mask;
			float t = Mathf.Clamp01(played / Mathf.Max(steps[n], 0.001f));
			conePos = Vector3.Lerp(conePos, points[n], t);
			coneRot = LerpAngles(coneRot, angles[n], t);
			power = Mathf.Lerp(power, points[n].w, t);
		}
		paint = strokeColors[strokes[n]];
		paint.a = power * power;
	}

	private bool Has(int at)
	{
		return at > 0 && at <= newest && numbers[at & mask] == at;
	}

	// Is there paint between this point and the previous one
	private bool Joined(int at)
	{
		return Has(at) && !starts[at & mask] && Has(at - 1);
	}

	// Every hand has eight stencil cameras, one of them works in a frame. Each point keeps its own shot:
	// a piece is painted a few frames later, but through the stencil as it was in the frame of the piece
	private Camera handCamera;
	private bool shooting;
	private bool shotTaken;
	private int turn;

	private void Shoot()
	{
		if (shooting) handCamera.enabled = false;
		shooting = mine;
		if (!mine) return;

		// a shot that belongs to a point must stay
		int count = handCameras.Length / 2;
		if (shotTaken) turn = (turn + 1) % count;
		int number = (pickup.currentHand == VRC_Pickup.PickupHand.Right ? 0 : count) + turn;
		handCamera = handCameras[number];
		handCamera.enabled = true;

		int from = Mathf.Max(rawCount - (fresh ? 2 : 1), 0);
		Aim(handCamera, conePos, coneRot, rawCount > 0 ? rawHits[from] : lastHit, dist, width);
		lastHit = Hit(conePos, Forward(coneRot), dist);
		shotPos = aimPos;
		shotPos.w = slots + number;
		shotRot = aimRot;
		shotTaken = fresh;
		if (!fresh) return;
		rawShotPoses[rawCount - 1] = shotPos;
		rawShotTurns[rawCount - 1] = shotRot;
	}

	private Vector4 aimPos;
	private Vector4 aimRot;

	// A stencil camera stands in the nozzle and sees a whole piece of a stroke: it looks between the wall point
	// where the piece begins and the one where it ends, its view is the cone of the spray plus
	// the angle between them. The piece lies on the diagonal of the frame, so the view can be narrower
	private void Aim(Camera camera, Vector3 pos, Vector3 rot, Vector3 from, float reach, float wide)
	{
		var forward = Forward(rot);
		var nozzle = pos + forward * 0.07f;
		var toFrom = (from - nozzle).normalized;
		// 4 more degrees because the point may still be moved a bit
		float view = Mathf.Min(4 + Mathf.Atan(0.25f * wide) * 2 * Mathf.Rad2Deg + Vector3.Angle(toFrom, forward) * 0.9f, 140);
		var look = (toFrom + forward).normalized;
		var up = (forward - toFrom).normalized;
		up += Vector3.Cross(look, up);
		var place = camera.transform;
		place.SetPositionAndRotation(nozzle + Vector3.up * 20, Quaternion.LookRotation(look, up));
		camera.fieldOfView = view;
		camera.farClipPlane = reach * 2 + 0.1f;
		aimPos = nozzle;
		aimRot = place.eulerAngles * Mathf.Deg2Rad;
		aimRot.w = view * 0.5f * Mathf.Deg2Rad;
	}

	// Gives the pieces of the strokes to the workers. Called by Graffiti after all the sprays are updated
	public void Draw()
	{
		if (mine)
		{
			// my points are painted at once, and the rest of the previous painter too
			CleanRaw();
			head = newest;
		}
		if (drawn >= newest && !active) return;

		int count = system.canvasCount;
		int color = -1;
		while (drawn < head)
		{
			int next = drawn + 1;
			if (Joined(next))
			{
				int n = next & mask;
				// the curve needs one more point, but does not wait for it forever
				if (next == newest && points[n].w > 0 && silence < 30) break;
				bool my = mine && next >= myFirst;
				if (count == slots) break;
				// two colors of one spray would be mixed in one frame, so the second one waits
				if (color != -1 && color != strokes[n]) break;
				color = strokes[n];
				if (my) Piece(canvas, count, next, shotPoses[n], shotTurns[n]);
				else
				{
					// every slot has its own stencil camera, it takes the shot of this piece right before the canvas
					Aim(slotCameras[count], points[n], angles[n], hits[drawn & mask], strokeDists[color], strokeWidths[color]);
					aimPos.w = count;
					Piece(canvas, count, next, aimPos, aimRot);
				}
				count++;
			}
			drawn = next;
		}
		system.canvasCount = count;

		// The rest is shown on the wall over the canvas, only to the painter: he must not feel the lag of his hand.
		// The others are late anyway, they see the canvas itself
		if (mine)
		{
			count = system.previewCount;
			// the waiting points are shown too, they are in the ring only for this
			int real = newest;
			for (int i = rawDone; i < rawCount; i++)
			{
				Store(newest + 1, rawPoints[i], rawAngles[i], rawSteps[i], rawStarts[i]);
				shotPoses[newest & mask] = rawShotPoses[i];
				shotTurns[newest & mask] = rawShotTurns[i];
			}
			for (int i = drawn + 1; i <= newest && count < slots; i++)
				if (Joined(i))
				{
					bool my = i >= myFirst;
					Piece(preview, count, i, my ? shotPoses[i & mask] : shotPos, my ? shotTurns[i & mask] : shotRot);
					count++;
				}
			if (active && sincePoint > 0 && count < slots)
			{
				Piece(preview, count, newest + 1, shotPos, shotRot);
				count++;
			}
			newest = real;
			system.previewCount = count;
		}
	}

	// A piece of a stroke that ends at this point. The point after the newest one is my hand
	private void Piece(Vector4[][] to, int slot, int at, Vector4 cameraPos, Vector4 cameraRot)
	{
		int a = (at - 1) & mask;
		int b = at & mask;
		int k = strokes[a];
		var p1 = points[a];
		var r1 = angles[a];
		var p0 = p1;
		var r0 = r1;
		if (!starts[a] && Has(at - 2))
		{
			p0 = points[(at - 2) & mask];
			r0 = angles[(at - 2) & mask];
			r0.z = steps[a];
		}
		Vector4 p2, r2;
		if (at > newest)
		{
			p2 = conePos;
			p2.w = trigger;
			r2 = coneRot;
			r2.z = 0;
			r1.z = sincePoint;
		}
		else
		{
			p2 = points[b];
			r2 = angles[b];
			r1.z = steps[b];
		}
		var p3 = p2;
		var r3 = r2;
		if (Joined(at + 1))
		{
			p3 = points[(at + 1) & mask];
			r3 = angles[(at + 1) & mask];
			r2.z = steps[(at + 1) & mask];
		}
		r0.w = strokeDists[k];
		r1.w = strokeWidths[k];
		r2.w = at & 4095;
		// the numbers of the drops must differ between the sprays
		r3.z = index;
		Put(to, slot, p0, p1, p2, p3, r0, r1, r2, r3, strokeColors[k], cameraPos, cameraRot);
		to[11][slot] = strokeStyles[k];
	}

	// What is in the angles is written in the shader
	private void Put(Vector4[][] to, int slot, Vector4 p0, Vector4 p1, Vector4 p2, Vector4 p3, Vector4 r0, Vector4 r1, Vector4 r2, Vector4 r3, Vector4 c, Vector4 cameraPos, Vector4 cameraRot)
	{
		to[0][slot] = p0;
		to[1][slot] = p1;
		to[2][slot] = p2;
		to[3][slot] = p3;
		to[4][slot] = r0;
		to[5][slot] = r1;
		to[6][slot] = r2;
		to[7][slot] = r3;
		to[8][slot] = c;
		to[9][slot] = cameraPos;
		to[10][slot] = cameraRot;
	}

	// The menus and the trigger, returns how hard it is pressed
	private float Control()
	{
		if (sprayHead.position.z > 0) return 0;

		if (pickup.currentHand == VRC_Pickup.PickupHand.Right)
		{
			if (colorPicker.activeSelf)
			{
				var pos = sprayHead.position + itemRot * Vector3.forward * 0.3f * colorPicker.transform.localScale.x;

				if (pos != Vector3.zero)

					colorPick.transform.position = pos;

				colorPick.transform.localPosition = Snap(colorPick.transform.localPosition);

				for (int i = 0; i < colorPalette.childCount; i++)
				{
					if ((colorPalette.GetChild(i).localPosition - colorPick.transform.localPosition).magnitude < 0.05f) colorPick.transform.position = colorPalette.GetChild(i).position;
				}
				pos = colorPick.transform.localPosition;
				if (pos.x > 1.1f || pos.y > 1.1f || pos.z > 1.1f) pos = pos / 1.2f + Vector3.one;
				color = new Color(pos.x, pos.y, pos.z, 0).gamma;
				colorPickMaterial.SetColor("_MyCol", color);
				sprayMaterial.SetColor("_Color", color);
				return 0;
			}

			if (menuOpen)
			{
				MoveMenu();
				return 0;
			}
		}

		return localPlayer.IsUserInVR() ? Input.GetAxis(pickup.currentHand == VRC_Pickup.PickupHand.Right ? "Oculus_CrossPlatform_SecondaryIndexTrigger" : "Oculus_CrossPlatform_PrimaryIndexTrigger") : Input.GetMouseButton(0) ? 0.5f : 0;
	}

	public override void OnDeserialization()
	{
		colorPickMaterial.SetColor("_MyCol", color);
		sprayMaterial.SetColor("_Color", color);
		ReadStyle();
		if (pickup.IsHeld) return;
		pickup.transform.localScale = Vector3.one * size;
	}

	public override void InputUse(bool value, UdonInputEventArgs args)
	{
		if (colorPicker.activeSelf && pickup.IsHeld && pickup.currentHand == VRC_Pickup.PickupHand.Right && pickup.currentPlayer == localPlayer && value && args.handType == HandType.RIGHT)
		{
			for (int i = 0; i < colorPalette.childCount; i++)
			{
				var ch = colorPalette.GetChild(i);
				if (ch.position == colorPick.transform.position)
				{
					Destroy(ch.gameObject);
					return;
				}
			}

			var isNeon = colorPick.transform.localPosition.x > 1.1f || colorPick.transform.localPosition.y > 1.1f || colorPick.transform.localPosition.z > 1.1f;
			var t = Instantiate(isNeon ? paletteExemBlack : paletteExem, colorPalette).transform;
			t.localScale *= 0.4f;
			t.localPosition = colorPick.transform.localPosition;
		}
	}

	public override void InputLookHorizontal(float value, UdonInputEventArgs args)
	{
		if (args.handType == HandType.LEFT) return;
		lookSide = value;
		TryClose();
	}

	// Only a released stick closes the menus: it is hard to hold it far and to move the hand
	private void TryClose()
	{
		if (Mathf.Abs(lookUp) > menuClose || Mathf.Abs(lookSide) > menuClose) return;
		if (colorPicker.activeSelf) colorPicker.SetActive(false);
		if (menuOpen) CloseMenu();
	}

	public override void InputLookVertical(float value, UdonInputEventArgs args)
	{
		if (!localPlayer.IsUserInVR()) return;

		if (args.handType == HandType.LEFT) return;

		lookUp = value;
		TryClose();

		if (!pickup.IsHeld) return;

		if (localPlayer != pickup.currentPlayer) return;

		if (pickup.currentHand == VRC_Pickup.PickupHand.Left) return;

		// one menu does not turn into another one, and a turn of the player is not a menu
		if (colorPicker.activeSelf || menuOpen) return;
		if (Mathf.Abs(value) < menuPush || Mathf.Abs(value) < Mathf.Abs(lookSide)) return;

		if (value > 0) OpenColorPicker();
		else OpenMenu();
	}

	private void OpenColorPicker()
	{
		colorPicker.SetActive(true);
		ResizeColorPicker();
		colorPicker.transform.position = sprayHead.position + itemRot * Vector3.forward * 0.3f * colorPicker.transform.localScale.x;
		colorPicker.transform.eulerAngles = new Vector3(0, itemRot.eulerAngles.y, 0);
		var pos = new Vector3(color.linear.r, color.linear.g, color.linear.b);
		if (pos.x > 1.1f || pos.y > 1.1f || pos.z > 1.1) pos = (pos - Vector3.one) * 1.2f;
		colorPick.transform.localPosition = pos;
		colorPicker.transform.position += colorPicker.transform.position - colorPick.transform.position;
		pos = colorPicker.transform.position;
		colorPickerMaterial.SetVector("_MyPos", new Vector4(pos.x, pos.y, pos.z, colorPicker.transform.rotation.eulerAngles.y / 180f * 3.14159265358979f));
		colorPickerMaterial.SetFloat("_MyScale", colorPicker.transform.localScale.x);
		colorNeonMaterial.SetVector("_MyPos", new Vector4(pos.x, pos.y, pos.z, colorPicker.transform.rotation.eulerAngles.y / 180f * 3.14159265358979f));
		colorNeonMaterial.SetFloat("_MyScale", colorPicker.transform.localScale.x);
	}

	// The panel appears so that the cursor is already at the current settings
	private void OpenMenu()
	{
		float eye = localPlayer.GetAvatarEyeHeightAsMeters();
		float scale = eye * menuMaterial.GetFloat("_Size");
		menuRow = menuMaterial.GetFloat("_RowLength");
		menu.localScale = Vector3.one * scale;
		menu.eulerAngles = new Vector3(0, itemRot.eulerAngles.y, 0);
		menuOrigin = MenuCursor() - menu.rotation * new Vector3(menuPoint.x, menuPoint.y, (1 - softness) * menuRow) * scale;
		menuMaterial.SetColor("_Color", color);
		menuOpen = true;
		// a trigger that is already pressed is not a click
		menuPressed = true;
		coneHeld = false;
		depthEnd = End(1 - softness, 0, 0);
		MoveMenu();
		menu.gameObject.SetActive(true);
	}

	private void CloseMenu()
	{
		menuOpen = false;
		menu.gameObject.SetActive(false);
	}

	private Vector3 MenuCursor()
	{
		return sprayHead.position + itemRot * Vector3.forward * 0.05f * localPlayer.GetAvatarEyeHeightAsMeters();
	}

	private void MoveMenu()
	{
		float scale = menu.localScale.x;
		var forward = menu.forward;
		var cursor = Quaternion.Inverse(menu.rotation) * (MenuCursor() - menuOrigin) / scale;
		float z = cursor.z;
		// the dot always follows the hand
		var dot = new Vector2(cursor.x, cursor.y);
		float r = dot.magnitude;

		// clockwise from the top
		float turn = Mathf.Atan2(dot.x, dot.y) * Mathf.Rad2Deg;
		if (turn < 0) turn += 360;
		// a zone is left only when the cursor has jumped over the empty place to another one
		int now = zone;
		int near = Mathf.Min((int)(turn / 60), 5);
		float border = r * Mathf.Sin((30 - Mathf.Abs(turn - near * 60 - 30)) * Mathf.Deg2Rad);
		// a held cone does not let the hand go to the figures
		if (r < hub || coneHeld) now = -1;
		else if (r > ringStart && border > gap) now = near;
		if (now != zone) Tick(zoneForce);
		zone = now;

		// the row stands still, the panel stops at its ends
		int end = End(z / menuRow, depthEnd, 0.04f);
		if (end != depthEnd && end != 0) Tick(stopForce);
		depthEnd = end;
		z = Mathf.Clamp(z, 0, menuRow);
		softness = 1 - z / menuRow;
		menu.position = menuOrigin + forward * z * scale;

		float pull = Input.GetAxis("Oculus_CrossPlatform_SecondaryIndexTrigger");
		bool pressed = pull > (menuPressed ? 0.4f : 0.6f);
		bool click = pressed && !menuPressed;
		menuPressed = pressed;
		if (click && zone >= 0)
		{
			modes ^= 1 << zone;
			Tick(modeForce);
		}
		coneHeld = zone < 0 && pressed && (coneHeld || click);
		if (!coneHeld) coneTurning = false;
		else if (r > 0.05f)
		{
			if (!coneTurning)
			{
				// the place of the press is the first width
				coneTurning = true;
				coneTurn = turn;
				coneEnd = 0;
			}
			// The hand can not jump from the widest cone to the narrowest one, only turn all the way back
			else coneTurn += Mathf.DeltaAngle(coneTurn, turn);
			// extra turns behind an end are forgotten
			if (coneTurn > 720) coneTurn -= 360;
			if (coneTurn < -360) coneTurn += 360;
			end = End(coneTurn / 360, coneEnd, 0.02f);
			if (end != coneEnd && end != 0) Tick(stopForce);
			coneEnd = end;
			cone = Mathf.Clamp01(coneTurn / 360);
		}

		// The ring stops where the settings end, the dot shows how far the hand is from the next zone
		float angle = 0;
		float last = 0;
		if (zone < 0) menuPoint = Around(coneTurning ? cone * 360 : turn, Mathf.Min(r, hub - cursorRing));
		else
		{
			angle = Mathf.DeltaAngle(zone * 60 + 30, turn);
			// aside from the middle of the zone and along it. The borders are straight, so the ring slides along them
			float side = Mathf.Abs(Mathf.Sin(angle * Mathf.Deg2Rad)) * r;
			float along = Mathf.Cos(angle * Mathf.Deg2Rad) * r;
			float over = gap + cursorRing - (along * 0.5f - side * 0.8660254f);
			if (over > 0)
			{
				side = Mathf.Max(side - over * 0.8660254f, 0);
				along += over * 0.5f;
			}
			r = Mathf.Clamp(Mathf.Sqrt(side * side + along * along), sizeStart, sizeEnd);
			last = LastAngle(r);
			angle = Mathf.Sign(angle) * Mathf.Min(Mathf.Atan2(side, along) * Mathf.Rad2Deg, last);
			menuPoint = Around(zone * 60 + 30 + angle, r);
		}
		if (dot.magnitude > 1.3f) dot *= 1.3f / dot.magnitude;

		// the size grows slowly near the center: small drops need more precision
		float far = Mathf.Clamp01((r - sizeStart) / (sizeEnd - sizeStart));
		float drop = 0.01f + 0.24f * far * far;
		angle = Mathf.Sign(angle) * Mathf.Clamp01((Mathf.Abs(angle) - stableAngle) / (last - stableAngle));

		menuMaterial.SetVector("_Cursor", new Vector4(menuPoint.x, menuPoint.y, zone, coneHeld ? 1 : 0));
		menuMaterial.SetVector("_Brush", new Vector4(drop, angle, softness, modes));
		menuMaterial.SetVector("_Cone", new Vector4(cone, dist * 0.7f, dot.x, dot.y));
		menuMaterial.SetVector("_Nozzle", sprayHead.position);
		menuMaterial.SetVector("_NozzleDir", itemRot * Vector3.forward);

		// the drops on the wall have the same size as in the menu
		width = 0.25f + 1.25f * cone;
		if (zone < 0) style = new Vector4(0, 0, softness, 0);
		else style = new Vector4(drop * scale / dist, angle, softness, zone + 1 + (modes >> zone & 1) * 8);
	}

	// Which end is reached, place is from 0 to 1. A trembling hand must not reach the same end many times,
	// so it has to go away from the end by the margin first
	private int End(float place, int last, float margin)
	{
		if (place <= (last < 0 ? margin : 0)) return -1;
		if (place >= (last > 0 ? 1 - margin : 1)) return 1;
		return 0;
	}

	private void Tick(float force)
	{
		localPlayer.PlayHapticEventInHand(pickup.currentHand, 0.05f, force, 1);
	}

	// Where the ring touches the border of a zone, the angle is from the middle of the zone
	private float LastAngle(float r)
	{
		return 30 - Mathf.Asin((gap + cursorRing) / r) * Mathf.Rad2Deg;
	}

	// clockwise from the top
	private Vector2 Around(float degrees, float r)
	{
		float angle = degrees * Mathf.Deg2Rad;
		return new Vector2(Mathf.Sin(angle) * r, Mathf.Cos(angle) * r);
	}

	// The settings of another player go to my menu, so it opens at them when I take the spray
	private void ReadStyle()
	{
		cone = (width - 0.25f) / 1.25f;
		int kind = Mathf.RoundToInt(style.w);
		zone = kind == 0 ? -1 : (kind & 7) - 1;
		softness = style.z;
		menuPoint = Vector2.zero;
		if (zone < 0) return;

		modes = modes & ~(1 << zone) | kind >> 3 << zone;
		// the menu is made for the height of the eyes, and dist is 0.75 of it
		float drop = style.x * 0.75f / menuMaterial.GetFloat("_Size");
		float r = Mathf.Lerp(sizeStart, sizeEnd, Mathf.Sqrt(Mathf.Clamp01((drop - 0.01f) / 0.24f)));
		float angle = style.y == 0 ? 0 : Mathf.Sign(style.y) * Mathf.Lerp(stableAngle, LastAngle(r), Mathf.Abs(style.y));
		menuPoint = Around(zone * 60 + 30 + angle, r);
	}

	private void ResizeColorPicker()
	{
		float size = pickup.currentPlayer.GetAvatarEyeHeightAsMeters() / 6;
		colorPicker.transform.localScale = Vector3.one * size;
		size *= 0.08f;
		var lineRenderers = colorPicker.GetComponentsInChildren<LineRenderer>();
		foreach (var lineRenderer in lineRenderers)
			lineRenderer.widthMultiplier = size;
	}

	Vector3 Snap(Vector3 v)
	{
		float best = float.MaxValue;
		Vector3 b = v;

		float d;
		Vector3 c;

		c = new Vector3(0f, 1.2f, Mathf.Clamp(v.z, 0f, 1.2f));
		d = (v - c).sqrMagnitude;
		if (d < best) { best = d; b = c; }

		c = new Vector3(0f, Mathf.Clamp(v.y, 0f, 1.2f), 1.2f);
		d = (v - c).sqrMagnitude;
		if (d < best) { best = d; b = c; }

		c = new Vector3(1.2f, 0f, Mathf.Clamp(v.z, 0f, 1.2f));
		d = (v - c).sqrMagnitude;
		if (d < best) { best = d; b = c; }

		c = new Vector3(Mathf.Clamp(v.x, 0f, 1.2f), 0f, 1.2f);
		d = (v - c).sqrMagnitude;
		if (d < best) { best = d; b = c; }

		c = new Vector3(1.2f, Mathf.Clamp(v.y, 0f, 1.2f), 0f);
		d = (v - c).sqrMagnitude;
		if (d < best) { best = d; b = c; }

		c = new Vector3(Mathf.Clamp(v.x, 0f, 1.2f), 1.2f, 0f);
		d = (v - c).sqrMagnitude;
		if (d < best) { best = d; b = c; }

		// cube
		c = new Vector3(
			Mathf.Clamp(v.x, 0f, 1f),
			Mathf.Clamp(v.y, 0f, 1f),
			Mathf.Clamp(v.z, 0f, 1f)
		);
		d = (v - c).sqrMagnitude;
		if (d < best) { best = d; b = c; }

		return b;
	}
}