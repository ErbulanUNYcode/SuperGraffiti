using UdonSharp;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon.Common;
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

	// the pose of the paint cone in the space of the canvas
	[System.NonSerialized] public Vector3 conePos;
	[System.NonSerialized] public Vector3 coneRot;
	// the stencil camera: euler angles and a half of the view, in radians
	[System.NonSerialized] public Vector4 shot;
	private Camera stencilCamera;
	private Vector3 lastHit;
	public Color col => color;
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
		stencilCamera = trafaretCam.GetComponent<Camera>();
		conePos = trafaretCam.position + Vector3.down * 20;
		localPlayer = Networking.LocalPlayer;
		if (!localPlayer.IsUserInVR()) pickup.enabled = false;
	}

	private void Update()
	{
		if (!pickup.IsHeld)
		{
			trafaretCam.gameObject.SetActive(false);
			if (color.a != 0 && Networking.IsOwner(gameObject))
			{
				color.a = 0;
				RequestSerialization();
			}
			pickup.pickupable = true;
			return;
		}

		var scale = pickup.currentPlayer.GetAvatarEyeHeightAsMeters() * 0.05f;
		pickup.transform.localScale = Vector3.one * scale;

		var poss = pickup.transform.position + scale * (pickup.transform.rotation * Vector3.forward) * 0.2f + scale * (pickup.transform.rotation * Vector3.up) * 2.06f;
		if (color.a == 0 && currentRuler != null) currentRuler.SetPosition(poss);

		var head = currentRuler != null ? currentRuler.GetPosition(poss) : poss;
		sprayHead.position = head;
		var forward = pickup.transform.forward;
		conePos = head + Vector3.down * 20 - forward * 0.07f;
		coneRot = pickup.transform.eulerAngles * Mathf.Deg2Rad;

		// The stencil camera covers the whole stroke of the frame: it looks between the last hit on the wall
		// and the current one, its view is the cone of the spray (28 degrees) plus the angle of the stroke.
		// The stroke lies on the diagonal of the frame, so the view can be narrower
		var look = forward;
		var up = Vector3.up;
		float view = 28;
		if (forward.z > 0.05f)
		{
			var toLast = (lastHit - head).normalized;
			view = Mathf.Min(28 + Vector3.Angle(toLast, forward) * 0.8f, 140);
			look = (toLast + forward).normalized;
			up = (forward - toLast).normalized;
			up += Vector3.Cross(look, up);
			lastHit = head - forward * (head.z / forward.z);
		}
		trafaretCam.SetPositionAndRotation(head, Quaternion.LookRotation(look, up));
		stencilCamera.fieldOfView = view;
		// the reach of the paint
		stencilCamera.farClipPlane = scale * 30 + 0.1f;
		shot = trafaretCam.eulerAngles * Mathf.Deg2Rad;
		shot.w = view * 0.5f * Mathf.Deg2Rad;
		pickup.AutoHold = Networking.LocalPlayer.IsUserInVR() ? VRC_Pickup.AutoHoldMode.No : VRC_Pickup.AutoHoldMode.Yes;

		if (localPlayer != pickup.currentPlayer)
		{
			if (Networking.IsOwner(gameObject))
				Networking.SetOwner(pickup.currentPlayer, gameObject);
			pickup.pickupable = false;
			return;
		}

		size = scale;

		if (sprayHead.position.z > 0)
		{
			return;
		}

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
				return;
			}

			if (grainChanger.activeSelf)
			{
				grain.transform.position = sprayHead.position + pickup.transform.forward * 0.3f * grainChanger.transform.localScale.x;
				grain.transform.localPosition = new Vector3(Mathf.Abs(grain.transform.localPosition.x) > 0.15 ? Mathf.Clamp(grain.transform.localPosition.x, -0.75f, 0.75f) : 0, 0, 0);
				grainMode = grain.transform.localPosition.x;
				grainMode = Mathf.Max(0, Mathf.Abs(grainMode) - 0.15f) * (grainMode > 0 ? 4 : -4);
				grainView.sprite = grainMode < 0 ? stars : grainMode > 0 ? circles : gradient;
				grain.transform.localScale = Vector3.one * (grainMode == 0 ? 0.1f : Mathf.Abs(grainMode / 25));
				return;
			}
		}

		var power = localPlayer.IsUserInVR() ? Input.GetAxis(pickup.currentHand == VRC_Pickup.PickupHand.Right ? "Oculus_CrossPlatform_SecondaryIndexTrigger" : "Oculus_CrossPlatform_PrimaryIndexTrigger") : Input.GetMouseButton(0) ? 0.5f : 0;

		color.a = power * power;

		if (!trafaretCam.gameObject.activeSelf) trafaretCam.gameObject.SetActive(true);

		RequestSerialization();
	}

	public override void OnDeserialization()
	{
		if (color.a == 0) trafaretCam.gameObject.SetActive(false);
		else trafaretCam.gameObject.SetActive(true);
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