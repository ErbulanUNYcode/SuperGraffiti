using UdonSharp;
using UnityEngine;
using VRC.SDK3.Rendering;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]

public class Graffiti : UdonSharpBehaviour
{
	[SerializeField] private GameObject colorPicker;
	[SerializeField] private Material material;
	[SerializeField] private Material markMaterial;
	[SerializeField] private Material skyMaterial;
	[SerializeField] private Spray[] sprays;
	[SerializeField] private ReadRenderTexture RTSync;
	// The workers: every frame the sprays bring up to 16 pieces of strokes for the canvas and 16 for the preview
	// on the wall. The names of these arrays in the shader, what is in them is in Spray.Put
	private string[] orderNames = new string[] { "_Point0", "_Point1", "_Point2", "_Point3", "_Angle0", "_Angle1", "_Angle2", "_Angle3", "_PieceColor", "_PieceShotPos", "_PieceShotRot", "_PieceStyle" };
	private Vector4[][] canvas;
	private Vector4[][] preview;
	[System.NonSerialized] public int canvasCount;
	[System.NonSerialized] public int previewCount;
	private int lastCanvasCount;
	private int lastPreviewCount;
	private int first;
	private MaterialPropertyBlock previewBlock;

	// the poses of the sprays now and in the last frame
	private Vector4[] positions, lastPositions;
	private Vector4[] rotations, lastRotations;
	private Vector4[] shotPositions, shotRotations;
	private Color[] colors;
	private float[] dists;



	private Vector4[] skip;

	[SerializeField] private MeshRenderer previewRenderer;
	[SerializeField] private Camera paintCamera;
	[SerializeField] private Camera markCamera;
	// one stencil camera for every slot of the canvas, and two for each hand of the player
	[SerializeField] private Camera[] slotCameras;
	[SerializeField] private Camera[] handCameras;
	private int lastRight = -1;
	private int lastLeft = -1;
	private bool contOneFrame = true;
	private bool clearing = true;
	private void Start()
	{
		var cam = VRCCameraSettings.ScreenCamera;
		var layers = cam.CullingMask;
		layers.value &= ~(1 << 25);
		cam.CullingMask = layers;
		// the textures may keep some garbage, so the first frame of the cameras clears them
		paintCamera.clearFlags = CameraClearFlags.SolidColor;
		paintCamera.backgroundColor = Color.clear;
		markCamera.clearFlags = CameraClearFlags.SolidColor;
		markCamera.backgroundColor = Color.clear;

		int count = sprays.Length;
		positions = new Vector4[count];
		lastPositions = new Vector4[count];
		rotations = new Vector4[count];
		lastRotations = new Vector4[count];
		shotPositions = new Vector4[count];
		shotRotations = new Vector4[count];
		colors = new Color[count];
		dists = new float[count];

		canvas = new Vector4[orderNames.Length][];
		preview = new Vector4[orderNames.Length][];
		for (int i = 0; i < orderNames.Length; i++)
		{
			canvas[i] = new Vector4[16];
			preview[i] = new Vector4[16];
		}
		previewBlock = new MaterialPropertyBlock();

		for (int i = 0; i < count; i++)
		{
			var s = sprays[i];
			s.index = i;
			s.system = this;
			s.canvas = canvas;
			s.preview = preview;
			s.slotCameras = slotCameras;
			s.handCameras = handCameras;
		}

		skip = new Vector4[sprays.Length];

		for (int i = 0; i < sprays.Length; i++)
		{
			skip[i] = new Vector4(0, 0, 1, 0);
		}
	}

	private void LateUpdate()
	{
		/*if (RTSync.Syncing)
		{
			material.SetVectorArray("_Pos", skip);
		}*/

		if (contOneFrame)
		{
			contOneFrame = false;
			return;
		}
		if (clearing)
		{
			clearing = false;
			paintCamera.clearFlags = CameraClearFlags.Nothing;
			markCamera.clearFlags = CameraClearFlags.Nothing;
		}

		int currentRight = -1;
		int currentLeft = -1;

		var swap = lastPositions;
		lastPositions = positions;
		positions = swap;
		swap = lastRotations;
		lastRotations = rotations;
		rotations = swap;

		// marks of the last frame have to be erased, even if nothing is held anymore
		bool erase = lastRight != -1 || lastLeft != -1;
		if (erase)
		{
			markMaterial.SetVectorArray("_PrevPos", lastPositions);
			markMaterial.SetVectorArray("_PrevRot", lastRotations);
			markMaterial.SetFloatArray("_PrevDist", dists);
		}
		skyMaterial.SetVectorArray("_RotPrev", lastRotations);

		canvasCount = 0;
		previewCount = 0;
		first++;
		for (int i = 0; i < sprays.Length; i++)
		{
			// everybody is the first in turn
			sprays[(i + first) % sprays.Length].Draw();

			var s = sprays[i];
			Vector4 pos = s.conePos;
			pos.w = s.coneWidth;
			positions[i] = pos;
			Vector4 rot = s.coneRot;
			// the sky throws the same figure
			rot.w = s.figure;
			rotations[i] = rot;
			colors[i] = s.paint;
			shotPositions[i] = s.shotPos;
			shotRotations[i] = s.shotRot;
			dists[i] = s.dist;
			if (s.isCurrentRight) currentRight = i;
			if (s.isCurrentLeft) currentLeft = i;
		}
		if (currentRight == -1)
		{
			colorPicker.SetActive(false);
		}

		skyMaterial.SetVectorArray("_Rot", rotations);
		skyMaterial.SetColorArray("_Col", colors);

		bool mark = currentRight != -1 || currentLeft != -1;
		markCamera.enabled = mark || erase;
		if (mark || erase)
		{
			markMaterial.SetInt("_PrevR", lastRight);
			markMaterial.SetInt("_PrevL", lastLeft);
			markMaterial.SetInt("_CurrentR", currentRight);
			markMaterial.SetInt("_CurrentL", currentLeft);
			markMaterial.SetVectorArray("_Pos", positions);
			markMaterial.SetVectorArray("_Rot", rotations);
			markMaterial.SetVectorArray("_ShotPos", shotPositions);
			markMaterial.SetVectorArray("_ShotRot", shotRotations);
			markMaterial.SetFloatArray("_Dist", dists);
		}
		lastRight = currentRight;
		lastLeft = currentLeft;

		paintCamera.enabled = canvasCount > 0;
		// my own pieces look through the cameras of the hands
		for (int i = 0; i < Mathf.Max(canvasCount, lastCanvasCount); i++)
			slotCameras[i].enabled = i < canvasCount && canvas[9][i].w < 16;
		// an order must be painted only once, even if the camera renders one more time:
		// after its frame the slot is cleared
		if (canvasCount > 0 || lastCanvasCount > 0)
		{
			for (int i = canvasCount; i < lastCanvasCount; i++) canvas[8][i] = Vector4.zero;
			lastCanvasCount = canvasCount;
			if (canvasCount == 0) material.SetVectorArray("_PieceColor", canvas[8]);
			else for (int i = 0; i < orderNames.Length; i++) material.SetVectorArray(orderNames[i], canvas[i]);
		}

		previewRenderer.enabled = previewCount > 0;
		if (previewCount > 0)
		{
			for (int i = previewCount; i < lastPreviewCount; i++) preview[8][i] = Vector4.zero;
			lastPreviewCount = previewCount;
			for (int i = 0; i < orderNames.Length; i++) previewBlock.SetVectorArray(orderNames[i], preview[i]);
			previewRenderer.SetPropertyBlock(previewBlock);
		}
	}
}
