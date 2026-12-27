using UdonSharp;
using UnityEngine;
using VRC.SDK3.Rendering;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]

public class Graffiti : UdonSharpBehaviour
{
	[SerializeField] private GameObject colorPicker;
	[SerializeField] private GameObject grainChanger;
	[SerializeField] private Material material;
	[SerializeField] private Material markMaterial;
	[SerializeField] private Material skyMaterial;
	[SerializeField] private Spray[] sprays;
	[SerializeField] private ReadRenderTexture RTSync;
	// the last four poses of every spray, 3 is the current frame
	private Vector4[] p0, p1, p2, p3;
	private Vector4[] r0, r1, r2, r3;
	private Color[] c2, c3;
	// the stencil cameras of the poses 2 and 3
	private Vector4[] s2, s3;
	private Vector4 durations = Vector4.one;
	private bool painted;
	// what the stencil cameras see, and a copy of it for the canvas, one slice per spray
	private Texture[] shots;
	private RenderTexture lastShots;
	private float[] dists;



	private Vector4[] skip;

	[SerializeField] private MeshRenderer meshRenderer;
	[SerializeField] private MeshRenderer markMeshRenderer;
	[SerializeField] private MeshRenderer previewRenderer;
	[SerializeField] private Camera paintCamera;
	[SerializeField] private Camera markCamera;
	private int lastRight = -1;
	private int lastLeft = -1;
	private bool contOneFrame = true;
	private void Start()
	{
		var cam = VRCCameraSettings.ScreenCamera;
		var layers = cam.CullingMask;
		layers.value &= ~(1 << 25);
		cam.CullingMask = layers;
		p0 = new Vector4[sprays.Length];
		p1 = new Vector4[sprays.Length];
		p2 = new Vector4[sprays.Length];
		p3 = new Vector4[sprays.Length];
		r0 = new Vector4[sprays.Length];
		r1 = new Vector4[sprays.Length];
		r2 = new Vector4[sprays.Length];
		r3 = new Vector4[sprays.Length];
		c2 = new Color[sprays.Length];
		c3 = new Color[sprays.Length];
		s2 = new Vector4[sprays.Length];
		s3 = new Vector4[sprays.Length];
		dists = new float[sprays.Length];

		shots = new Texture[sprays.Length];
		for (int i = 0; i < sprays.Length; i++)
			shots[i] = material.GetTexture("_TrafTex" + i);
		lastShots = (RenderTexture)material.GetTexture("_TrafPrev");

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
		meshRenderer.enabled = false;
		markMeshRenderer.enabled = false;

		int currentRight = -1;
		int currentLeft = -1;

		// the oldest arrays are reused for the new frame
		var oldest = p0;
		p0 = p1;
		p1 = p2;
		p2 = p3;
		p3 = oldest;
		oldest = r0;
		r0 = r1;
		r1 = r2;
		r2 = r3;
		r3 = oldest;
		var oldestColors = c2;
		c2 = c3;
		c3 = oldestColors;
		oldest = s2;
		s2 = s3;
		s3 = oldest;
		durations.x = durations.y;
		durations.y = durations.z;
		durations.z = Mathf.Max(Time.deltaTime, 0.001f);
		// golden ratio: the noise of every frame fills the gaps of the previous ones
		durations.w = Mathf.Repeat(durations.w + 0.618034f, 1);

		// marks of the last frame have to be erased, even if nothing is held anymore
		bool erase = lastRight != -1 || lastLeft != -1;
		if (erase)
		{
			markMaterial.SetVectorArray("_PrevPos", p2);
			markMaterial.SetVectorArray("_PrevRot", r2);
			markMaterial.SetFloatArray("_PrevDist", dists);
		}
		skyMaterial.SetVectorArray("_RotPrev", r2);

		bool paint = false;
		for (int i = 0; i < sprays.Length; i++)
		{
			var s = sprays[i];
			p3[i] = s.conePos;
			r3[i] = s.coneRot;
			s3[i] = s.shot;
			c3[i] = s.col;
			if (c3[i].a > 0)
			{
				paint = true;
				// the seed of the old grains
				p3[i].w = Random.value;
				r3[i].w = Random.value;
			}
			// the cameras render after LateUpdate, so the shot of the last frame is still there
			if (c2[i].a > 0) VRCGraphics.Blit(shots[i], lastShots, 0, i);
			dists[i] = s.dist;
			if (s.isCurrentRight) currentRight = i;
			if (s.isCurrentLeft) currentLeft = i;
		}
		if (currentRight == -1)
		{
			colorPicker.SetActive(false);
			grainChanger.SetActive(false);
		}

		skyMaterial.SetVectorArray("_Rot", r3);
		skyMaterial.SetColorArray("_Col", c3);

		bool mark = currentRight != -1 || currentLeft != -1;
		markCamera.enabled = mark || erase;
		if (mark || erase)
		{
			markMaterial.SetInt("_PrevR", lastRight);
			markMaterial.SetInt("_PrevL", lastLeft);
			markMaterial.SetInt("_CurrentR", currentRight);
			markMaterial.SetInt("_CurrentL", currentLeft);
			markMaterial.SetVectorArray("_Pos", p3);
			markMaterial.SetVectorArray("_Rot", r3);
			markMaterial.SetVectorArray("_Shot", s3);
			markMaterial.SetFloatArray("_Dist", dists);
		}
		lastRight = currentRight;
		lastLeft = currentLeft;

		// the canvas is one frame behind, the preview covers the last segment on the wall
		previewRenderer.enabled = paint;
		paintCamera.enabled = painted;
		bool draw = paint || painted;
		painted = paint;
		if (!draw) return;

		material.SetVectorArray("_P0", p0);
		material.SetVectorArray("_P1", p1);
		material.SetVectorArray("_P2", p2);
		material.SetVectorArray("_P3", p3);
		material.SetVectorArray("_R0", r0);
		material.SetVectorArray("_R1", r1);
		material.SetVectorArray("_R2", r2);
		material.SetVectorArray("_R3", r3);
		material.SetVectorArray("_S2", s2);
		material.SetVectorArray("_S3", s3);
		material.SetColorArray("_C2", c2);
		material.SetColorArray("_C3", c3);
		material.SetVector("_Dt", durations);
		material.SetFloatArray("_Dist", dists);
		material.SetVector("_Grain1", new Vector4(sprays[0].gr, sprays[1].gr, sprays[2].gr, sprays[3].gr) * 2);
		material.SetVector("_Grain2", new Vector4(sprays[4].gr, sprays[5].gr, sprays[6].gr, sprays[7].gr) * 2);
	}
}
