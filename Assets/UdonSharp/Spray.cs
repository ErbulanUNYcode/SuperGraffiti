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
	[UdonSynced] private float grainMode = 0;
	[SerializeField] private GameObject grainChanger;
	[SerializeField] private GameObject grain;
	[SerializeField] private SpriteRenderer grainView;
	[SerializeField] private Sprite gradient;
	[SerializeField] private Sprite stars;
	[SerializeField] private Sprite circles;
	[SerializeField] private VRCPickup pickup;
	[SerializeField] private Transform sprayHead;
	[UdonSynced] private float size = 0.1f;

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
	// what does not change during a stroke: the color and the size
	private const int strokeMask = 15;
	private Vector4[] strokeColors = new Vector4[strokeMask + 1];
	private float[] strokeDists = new float[strokeMask + 1];
	private float[] strokeGrains = new float[strokeMask + 1];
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
	// a point was made in this frame, there is no shot for it yet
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
	private float sentGrain;
	private float sentSize;
	private float nextSync;

	public float dist => pickup.transform.localScale.x * 15;
	public float gr => grainMode;
	public bool isCurrentRight => pickup.IsHeld && pickup.currentPlayer == localPlayer && pickup.currentHand == VRC_Pickup.PickupHand.Right;
	public bool isCurrentLeft => pickup.IsHeld && pickup.currentPlayer == localPlayer && pickup.currentHand == VRC_Pickup.PickupHand.Left;

	private VRCPlayerApi localPlayer;
	[SerializeField]
	private Ruler currentRuler;

	private void Start()
	{
		color = sprayMaterial.GetColor("_Color");
		color.a = 0;
		conePos = sprayHead.position + Vector3.down * 20;
		localPlayer = Networking.LocalPlayer;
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

		if (held) Hold();
		else pickup.pickupable = true;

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
			Record(step, fromPos, fromRot);
			// my points are painted at once, and the rest of the previous painter too
			head = newest;
			paint = color;
			paint.a = trigger * trigger;
			Sync();
		}
		else
		{
			if (active)
			{
				// the spray was dropped in the middle of a stroke
				AddMine(fromPos, fromRot, 0, sincePoint + step, false);
				head = newest;
			}
			Play(step);
		}
		Shoot();
	}

	private void Hold()
	{
		var hand = pickup.transform;
		var scale = pickup.currentPlayer.GetAvatarEyeHeightAsMeters() * 0.05f;
		hand.localScale = Vector3.one * scale;

		var poss = hand.position + scale * (hand.rotation * Vector3.forward) * 0.2f + scale * (hand.rotation * Vector3.up) * 2.06f;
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

		conePos = head + Vector3.down * 20 - hand.forward * 0.07f;
		coneRot = hand.eulerAngles * Mathf.Deg2Rad;
		size = scale;
	}

	// The color, the grain and the shape of the spray itself. The paint goes by events
	private void Sync()
	{
		if (Time.time < nextSync) return;
		if (color == sentColor && grainMode == sentGrain && size == sentSize) return;
		sentColor = color;
		sentGrain = grainMode;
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
			AddMine(fromPos, fromRot, 0, sincePoint - step, true);
			sincePoint = step;
		}
		if (trigger > 0 && sincePoint < minStep) return;
		// zero ends the stroke
		AddMine(conePos, coneRot, trigger, Mathf.Max(sincePoint, 0.01f), false);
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

	private void AddMine(Vector3 pos, Vector3 rot, float power, float step, bool start)
	{
		if (start)
		{
			var c = color;
			brush = new float[] { c.r, c.g, c.b, dist, grainMode };
			AddBrush(brush);
			sincePack = 0;
		}

		// 24 meters around the canvas with a step of 0.4 mm, up to half a second
		int i = packed * pointSize;
		packet[i] = Round((pos.x + 12) / 24, 65535);
		packet[i + 1] = Round((pos.y + 7.5f) / 24, 65535);
		packet[i + 2] = Round((pos.z + 24) / 24, 65535);
		packet[i + 3] = Round(Mathf.Repeat(rot.x / (Mathf.PI * 2), 1), 65535);
		packet[i + 4] = Round(Mathf.Repeat(rot.y / (Mathf.PI * 2), 1), 65535);
		int last = Mathf.RoundToInt(power * 32767);
		packet[i + 5] = (ushort)(start ? 32768 : last);
		packet[i + 6] = Round(step / 15, 65535);
		AddPoint(newest + 1, packet, i);
		fresh = true;
		packed++;

		active = start || last > 0;
		if (active && packed < maxPack && sincePack < packStep) return;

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
		strokeGrains[stroke] = values[4];
	}

	private void AddPoint(int at, ushort[] data, int i)
	{
		int n = at & mask;
		int last = data[i + 5];
		var pos = new Vector4(data[i] * (24 / 65535f) - 12, data[i + 1] * (24 / 65535f) - 7.5f, data[i + 2] * (24 / 65535f) - 24, (last & 32767) / 32767f);
		var rot = new Vector4(data[i + 3] * (Mathf.PI * 2 / 65535f), data[i + 4] * (Mathf.PI * 2 / 65535f), 0, 0);
		numbers[n] = at;
		steps[n] = data[i + 6] * (15 / 65535f);
		points[n] = pos;
		angles[n] = rot;
		starts[n] = last >= 32768;
		strokes[n] = stroke;
		hits[n] = Hit(pos, Forward(rot), strokeDists[stroke]);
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

	// Every hand has two stencil cameras that work in turn. The preview and the mark look through the shot of this frame,
	// and the canvas through the shot of the last one: it is still whole in the texture of the other camera
	private Camera handCamera;
	private bool shooting;
	private int side;
	private Vector4 lastShotPos;
	private Vector4 lastShotRot;

	private void Shoot()
	{
		if (shooting) handCamera.enabled = false;
		shooting = mine;
		if (!mine) return;

		side = 1 - side;
		int number = (pickup.currentHand == VRC_Pickup.PickupHand.Right ? 0 : 2) + side;
		handCamera = handCameras[number];
		handCamera.enabled = true;

		Aim(handCamera, conePos, coneRot, active && Has(drawn) ? hits[drawn & mask] : lastHit, dist);
		lastHit = Hit(conePos, Forward(coneRot), dist);
		lastShotPos = shotPos;
		lastShotRot = shotRot;
		shotPos = aimPos;
		shotPos.w = slots + number;
		shotRot = aimRot;
	}

	private Vector4 aimPos;
	private Vector4 aimRot;

	// A stencil camera stands in the nozzle and sees a whole piece of a stroke: it looks between the wall point
	// where the piece begins and the one where it ends, its view is the cone of the spray (28 degrees) plus
	// the angle between them. The piece lies on the diagonal of the frame, so the view can be narrower
	private void Aim(Camera camera, Vector3 pos, Vector3 rot, Vector3 from, float reach)
	{
		var forward = Forward(rot);
		var nozzle = pos + forward * 0.07f;
		var toFrom = (from - nozzle).normalized;
		float view = Mathf.Min(28 + Vector3.Angle(toFrom, forward) * 0.9f, 140);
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
				if (my && fresh && next == newest) break;
				if (count == slots) break;
				// two colors of one spray would be mixed in one frame, so the second one waits
				if (color != -1 && color != strokes[n]) break;
				color = strokes[n];
				if (my) Piece(canvas, count, next, lastShotPos, lastShotRot);
				else
				{
					// every slot has its own stencil camera, it takes the shot of this piece right before the canvas
					Aim(slotCameras[count], points[n], angles[n], hits[drawn & mask], strokeDists[color]);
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
			for (int i = drawn + 1; i <= newest && count < slots; i++)
				if (Joined(i))
				{
					Piece(preview, count, i, shotPos, shotRot);
					count++;
				}
			if (active && sincePoint > 0 && count < slots)
			{
				Piece(preview, count, newest + 1, shotPos, shotRot);
				count++;
			}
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
		r1.w = strokeGrains[k] * 2;
		r2.w = at & 4095;
		// the numbers of the drops must differ between the sprays
		r3.z = index;
		Put(to, slot, p0, p1, p2, p3, r0, r1, r2, r3, strokeColors[k], cameraPos, cameraRot);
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
				var pos = sprayHead.position + pickup.transform.forward * 0.3f * colorPicker.transform.localScale.x;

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

			if (grainChanger.activeSelf)
			{
				grain.transform.position = sprayHead.position + pickup.transform.forward * 0.3f * grainChanger.transform.localScale.x;
				grain.transform.localPosition = new Vector3(Mathf.Abs(grain.transform.localPosition.x) > 0.15 ? Mathf.Clamp(grain.transform.localPosition.x, -0.75f, 0.75f) : 0, 0, 0);
				grainMode = grain.transform.localPosition.x;
				grainMode = Mathf.Max(0, Mathf.Abs(grainMode) - 0.15f) * (grainMode > 0 ? 4 : -4);
				grainView.sprite = grainMode < 0 ? stars : grainMode > 0 ? circles : gradient;
				grain.transform.localScale = Vector3.one * (grainMode == 0 ? 0.1f : Mathf.Abs(grainMode / 25));
				return 0;
			}
		}

		return localPlayer.IsUserInVR() ? Input.GetAxis(pickup.currentHand == VRC_Pickup.PickupHand.Right ? "Oculus_CrossPlatform_SecondaryIndexTrigger" : "Oculus_CrossPlatform_PrimaryIndexTrigger") : Input.GetMouseButton(0) ? 0.5f : 0;
	}

	public override void OnDeserialization()
	{
		colorPickMaterial.SetColor("_MyCol", color);
		sprayMaterial.SetColor("_Color", color);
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

	public override void InputLookVertical(float value, UdonInputEventArgs args)
	{
		if (!localPlayer.IsUserInVR()) return;

		if (args.handType == HandType.LEFT) return;

		if (!pickup.IsHeld) return;

		if (localPlayer != pickup.currentPlayer) return;

		if (pickup.currentHand == VRC_Pickup.PickupHand.Left) return;


		if (value > 0.8)
		{
			if (colorPicker.activeSelf) return;
			grainChanger.SetActive(false);
			colorPicker.SetActive(true);
			ResizeColorPicker();
			colorPicker.transform.position = sprayHead.position + pickup.transform.forward * 0.3f * colorPicker.transform.localScale.x;
			colorPicker.transform.eulerAngles = new Vector3(0, pickup.transform.eulerAngles.y, 0);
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
		else if (value < -0.8)
		{
			if (grainChanger.activeSelf) return;
			colorPicker.SetActive(false);
			grainChanger.SetActive(true);
			var c = color;
			c.a = 1;
			grainView.color = c;
			ResizeGrainChanger();
			grainChanger.transform.position = sprayHead.position + pickup.transform.forward * 0.3f * grainChanger.transform.localScale.x;
			grainChanger.transform.eulerAngles = new Vector3(0, pickup.transform.eulerAngles.y, 0);
			grain.transform.localPosition = new Vector3(grainMode == 0f ? 0f : (Mathf.Abs(grainMode) / 4f + 0.15f) * Mathf.Sign(grainMode), 0f, 0f);
			grainChanger.transform.position += grainChanger.transform.position - grain.transform.position;
		}
		else if (value > -0.2 && value < 0.2)
		{
			if (colorPicker.activeSelf)
				colorPicker.SetActive(false);
			if (grainChanger.activeSelf)
				grainChanger.SetActive(false);
		}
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

	private void ResizeGrainChanger()
	{
		float size = pickup.currentPlayer.GetAvatarEyeHeightAsMeters() / 6;
		grainChanger.transform.localScale = Vector3.one * size;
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