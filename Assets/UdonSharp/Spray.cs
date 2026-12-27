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
	[SerializeField] private Transform trafaretCam;
	[SerializeField] private Transform sprayHead;
	[UdonSynced] private float size = 0.1f;

	// How far behind the painter the others see the paint. Has to be close to the lag of the spray itself
	[SerializeField] private float delay = 0.3f;

	// the pose of the paint cone now, in the space of the canvas, angles are in radians
	[System.NonSerialized] public Vector3 conePos;
	[System.NonSerialized] public Vector3 coneRot;
	// the color of the spray, alpha is the power of the paint now
	[System.NonSerialized] public Color paint = Color.clear;
	// the stencil camera of this frame: its place, then its euler angles and a half of the view in radians
	[System.NonSerialized] public Vector4 shotPos;
	[System.NonSerialized] public Vector4 shotRot;
	private Camera stencilCamera;
	private Vector3 lastHit;

	// given by Graffiti
	[System.NonSerialized] public Graffiti system;
	[System.NonSerialized] public int index;
	[System.NonSerialized] public Vector4[][] canvas;
	[System.NonSerialized] public Vector4[][] preview;
	[System.NonSerialized] public Texture stencil;
	[System.NonSerialized] public RenderTexture lastStencils;

	// Everything is painted from points, there are 30 of them per second. The painter rounds a point for
	// the network and paints from the rounded one too, so the line is the same for everybody.
	// A point lives in the ring by its tick
	private const int ring = 128;
	private const int mask = 127;
	private const float rate = 30;
	private const int pointSize = 6;
	private const int pack = 3;
	private int[] ticks = new int[ring];
	private Vector4[] points = new Vector4[ring]; // w is the trigger
	private Vector4[] angles = new Vector4[ring];
	private Vector3[] hits = new Vector3[ring];
	private bool[] starts = new bool[ring];
	private int[] strokes = new int[ring];
	// what does not change during a stroke: the color and the size
	private const int strokeMask = 15;
	private Vector4[] strokeColors = new Vector4[strokeMask + 1];
	private float[] strokeDists = new float[strokeMask + 1];
	private float[] strokeGrains = new float[strokeMask + 1];
	private int stroke;

	// the time in ticks, the newest point and the last one that is already on the canvas
	private int tick = 1;
	private float phase;
	private int newest;
	private int drawn;

	// my own stroke
	private bool mine;
	private bool active;
	private float trigger;
	private float peak;
	private ushort[] packet;
	private float[] brush;
	private float[] noBrush = new float[0];
	private int packed;

	// the shot of the last frame is copied for the canvas when a tick has passed
	private bool shotReady;
	private int shotReadyTick;
	private int shotTick;
	private Vector4 lastShotPos;
	private Vector4 lastShotRot;
	private Vector4 shotReadyPos;
	private Vector4 shotReadyRot;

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
		stencilCamera = trafaretCam.GetComponent<Camera>();
		conePos = trafaretCam.position + Vector3.down * 20;
		localPlayer = Networking.LocalPlayer;
		if (!localPlayer.IsUserInVR()) pickup.enabled = false;
	}

	private void Update()
	{
		var fromPos = conePos;
		var fromRot = coneRot;
		float fromTrigger = trigger;
		bool wasMine = mine;
		bool held = pickup.IsHeld;
		mine = held && pickup.currentPlayer == localPlayer;
		trigger = 0;

		if (held) Hold();
		else pickup.pickupable = true;

		// a freeze must not paint a long line
		float step = Mathf.Min(Time.deltaTime, 0.3f) * rate;
		if (mine)
		{
			if (!wasMine)
			{
				fromPos = conePos;
				fromRot = coneRot;
				// the rest of the previous painter is finished first
				tick = Mathf.Max(tick, newest) + 1;
				phase = 0;
			}
			trigger = Control();
			// a resting trigger may tremble near zero
			if (trigger < 0.01f) trigger = 0;
			Record(step, fromPos, fromRot, fromTrigger);
			paint = color;
			paint.a = trigger * trigger;
			Sync();
		}
		else
		{
			// the spray was dropped in the middle of a stroke
			if (active) AddMine(tick + 1, fromPos, fromRot, 0, false);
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

	// Makes points of my stroke, exactly 30 per second whatever the frame rate is
	private void Record(float step, Vector3 fromPos, Vector3 fromRot, float fromTrigger)
	{
		if (trigger > peak) peak = trigger;
		phase += step;
		while (phase >= 1)
		{
			phase -= 1;
			tick++;
			if (!active) continue;

			// the tick was somewhere between two frames
			float t = Mathf.Clamp01(1 - phase / step);
			float power = 0;
			// zero ends the stroke, but a click shorter than a tick has to leave a dot
			if (trigger > 0) power = Mathf.Max(Mathf.Lerp(fromTrigger, trigger, t), 0.002f);
			else if (points[newest & mask].w == 0) power = peak;
			AddMine(tick, Vector3.Lerp(fromPos, conePos, t), LerpAngles(fromRot, coneRot, t), power, false);
			peak = trigger;
		}
		if (!active && trigger > 0 && newest < tick) AddMine(tick, conePos, coneRot, 0, true);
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

	private void AddMine(int at, Vector3 pos, Vector3 rot, float power, bool start)
	{
		if (start)
		{
			var c = color;
			brush = new float[] { c.r, c.g, c.b, dist, grainMode };
			AddBrush(brush);
		}
		if (packed == 0) packet = new ushort[pack * pointSize];

		// 24 meters around the canvas with a step of 0.4 mm
		int i = packed * pointSize;
		packet[i] = Round((pos.x + 12) / 24, 65535);
		packet[i + 1] = Round((pos.y + 7.5f) / 24, 65535);
		packet[i + 2] = Round((pos.z + 24) / 24, 65535);
		packet[i + 3] = Round(Mathf.Repeat(rot.x / (Mathf.PI * 2), 1), 65535);
		packet[i + 4] = Round(Mathf.Repeat(rot.y / (Mathf.PI * 2), 1), 65535);
		int last = Mathf.RoundToInt(power * 32767);
		packet[i + 5] = (ushort)(start ? 32768 : last);
		AddPoint(at, packet, i);
		packed++;

		active = start || last > 0;
		if (active && packed < pack) return;

		var data = packet;
		if (packed < pack)
		{
			data = new ushort[packed * pointSize];
			System.Array.Copy(packet, data, data.Length);
		}
		SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(Points), at - packed + 1, data, brush);
		brush = noBrush;
		packed = 0;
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
		ticks[n] = at;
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
	[NetworkCallable(20)]
	public void Points(int first, ushort[] data, float[] brush)
	{
		if (mine) return;
		int count = data.Length / pointSize;
		int lag = Mathf.CeilToInt(delay * rate);
		bool far = first <= newest || first > newest + 60;
		if (brush.Length > 0)
		{
			AddBrush(brush);
			if (far || drawn >= newest)
			{
				newest = first - 1;
				drawn = newest;
				shotTick = newest;
				shotReady = false;
				tick = first + count - 1 - lag;
				phase = 0;
			}
		}
		// the beginning of this stroke was not here
		else if (far || newest == 0) return;

		for (int i = 0; i < count; i++) AddPoint(first + i, data, i * pointSize);

		// packets come unevenly, so the clock only slowly follows them
		float late = newest - lag - tick - phase;
		if (Mathf.Abs(late) > 15) tick = newest - lag;
		else phase += late * 0.1f;
	}

	// The pose of another painter comes from the points
	private void Play(float step)
	{
		paint.a = 0;
		if (drawn >= newest) return;
		phase += step;
		while (phase >= 1)
		{
			phase -= 1;
			tick++;
		}
		while (phase < 0)
		{
			phase += 1;
			tick--;
		}

		int a = Mathf.Min(tick, newest);
		// not started yet: wait at the first point
		if (a <= drawn) a = Has(drawn) ? drawn : drawn + 1;
		if (!Has(a)) return;
		int n = a & mask;
		conePos = points[n];
		coneRot = angles[n];
		float power = points[n].w;
		if (a == tick && Joined(a + 1))
		{
			n = (a + 1) & mask;
			conePos = Vector3.Lerp(conePos, points[n], phase);
			coneRot = LerpAngles(coneRot, angles[n], phase);
			power = Mathf.Lerp(power, points[n].w, phase);
		}
		if (tick > newest) power = 0;
		paint = strokeColors[strokes[n]];
		paint.a = power * power;
	}

	private bool Has(int at)
	{
		return at > 0 && at <= newest && ticks[at & mask] == at;
	}

	// Is there paint between this point and the previous one
	private bool Joined(int at)
	{
		return Has(at) && !starts[at & mask] && Has(at - 1);
	}

	// The stencil camera covers all the paint that is not on the canvas yet: it looks between the wall point
	// where this paint begins and the current one, its view is the cone of the spray (28 degrees) plus the angle
	// between them. The stroke lies on the diagonal of the frame, so the view can be narrower
	private void Shoot()
	{
		bool wet = drawn < newest || active;
		var cam = trafaretCam.gameObject;
		if (cam.activeSelf != (mine || wet)) cam.SetActive(mine || wet);
		if (!mine && !wet) return;

		float reach = mine ? dist : strokeDists[strokes[newest & mask]];
		var forward = Forward(coneRot);
		var nozzle = conePos + forward * 0.07f;
		var hit = Hit(conePos, forward, reach);
		var from = lastHit;
		lastHit = hit;
		if (wet)
		{
			if (Has(drawn)) from = hits[drawn & mask];
			else if (Has(drawn + 1)) from = hits[(drawn + 1) & mask];
		}

		var toFrom = (from - nozzle).normalized;
		float view = Mathf.Min(28 + Vector3.Angle(toFrom, forward) * 0.9f, 140);
		var look = (toFrom + forward).normalized;
		var up = (forward - toFrom).normalized;
		up += Vector3.Cross(look, up);
		trafaretCam.SetPositionAndRotation(nozzle + Vector3.up * 20, Quaternion.LookRotation(look, up));
		stencilCamera.fieldOfView = view;
		stencilCamera.farClipPlane = reach * 2 + 0.1f;
		shotPos = nozzle;
		shotRot = trafaretCam.eulerAngles * Mathf.Deg2Rad;
		shotRot.w = view * 0.5f * Mathf.Deg2Rad;
	}

	// Gives the pieces of the strokes to the workers. Called by Graffiti after all the sprays are updated
	public void Draw()
	{
		if (shotReady)
		{
			// the cameras render after LateUpdate, so the shot of the last frame is still there
			VRCGraphics.Blit(stencil, lastStencils, 0, index);
			lastShotPos = shotReadyPos;
			lastShotRot = shotReadyRot;
			shotTick = shotReadyTick;
			shotReady = false;
		}
		if (drawn >= newest && !active) return;

		int count = system.canvasCount;
		int color = -1;
		while (drawn < newest)
		{
			int next = drawn + 1;
			if (next > tick) break;
			if (Joined(next))
			{
				if (next > shotTick) break;
				int n = next & mask;
				// the curve needs one more point, but does not wait for it forever
				if (next == newest && points[n].w > 0 && tick < newest + 30) break;
				if (count == 8) break;
				// two colors of one spray would be mixed in one frame, so the second one waits
				if (color != -1 && color != strokes[n]) break;
				color = strokes[n];
				Order(canvas, count++, next, index + 8, lastShotPos, lastShotRot);
			}
			drawn = next;
		}
		system.canvasCount = count;

		// The rest is shown on the wall over the canvas, only to the painter: he must not feel the lag of his hand.
		// The others are late anyway, they see the canvas itself
		if (mine)
		{
			count = system.previewCount;
			for (int i = drawn + 1; i <= newest && count < 8; i++)
				if (Joined(i)) Order(preview, count++, i, index, shotPos, shotRot);
			if (active && phase > 0 && count < 8) Order(preview, count++, newest + 1, index, shotPos, shotRot);
			system.previewCount = count;
		}

		if (tick > shotTick)
		{
			shotReady = true;
			shotReadyTick = tick;
			shotReadyPos = shotPos;
			shotReadyRot = shotRot;
		}
	}

	// A piece of a stroke that ends at this point.
	// The point after the newest one is my hand
	private void Order(Vector4[][] to, int slot, int at, int shot, Vector4 cameraPos, Vector4 cameraRot)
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
			r0.z = 1;
		}
		float live = Mathf.Max(phase, 0.05f);
		r1.z = 1;
		Vector4 p2, r2, p3, r3;
		if (at > newest)
		{
			p2 = conePos;
			p2.w = trigger;
			r2 = coneRot;
			r1.z = live;
			r2.z = 0;
			p3 = p2;
			r3 = r2;
		}
		else
		{
			p2 = points[b];
			r2 = angles[b];
			p3 = p2;
			r3 = r2;
			if (Joined(at + 1))
			{
				p3 = points[(at + 1) & mask];
				r3 = angles[(at + 1) & mask];
				r2.z = 1;
			}
			else if (active && at == newest)
			{
				p3 = conePos;
				r3 = coneRot;
				r2.z = live;
			}
		}
		// the durations are in z, the rest of the piece is in w
		r0.w = strokeDists[k];
		r1.w = strokeGrains[k] * 2;
		r2.w = at & 4095;
		r3.w = shot;
		to[0][slot] = p0;
		to[1][slot] = p1;
		to[2][slot] = p2;
		to[3][slot] = p3;
		to[4][slot] = r0;
		to[5][slot] = r1;
		to[6][slot] = r2;
		to[7][slot] = r3;
		to[8][slot] = strokeColors[k];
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