#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public static class SkyFluidSetup
{
	private const string folder = "Assets/Shaders/Sky/";

	[MenuItem("Tools/Sky Fluid/Setup scene")]
	private static void Setup()
	{
		var sim = new Material(Shader.Find("CustomRenderTexture/SkyFluidSim"));
		AssetDatabase.CreateAsset(sim, folder + "SkyFluidSim.mat");
		var velocity = CreateCube("SkyVelocity", 64, sim, 0);
		var color = CreateCube("SkyColor", 256, sim, 1);
		sim.SetTexture("_Vel", velocity);

		var sky = new Material(Shader.Find("Skybox/SkyFluid"));
		sky.SetTexture("_Sky", color);
		AssetDatabase.CreateAsset(sky, folder + "SkyFluid.mat");
		AssetDatabase.SaveAssets();

		RenderSettings.skybox = sky;

		var floor = GameObject.Find("Floor (1)").GetComponent<MeshRenderer>();
		Undo.RecordObject(floor, "Sky Fluid");
		floor.enabled = false;

		var graffiti = new SerializedObject(Object.FindObjectOfType<Graffiti>());
		graffiti.FindProperty("skyMaterial").objectReferenceValue = sim;
		graffiti.ApplyModifiedProperties();

		EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
		Debug.Log("Sky Fluid: ready");
	}

	private static CustomRenderTexture CreateCube(string name, int size, Material material, int pass)
	{
		var crt = new CustomRenderTexture(size, size, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
		{
			dimension = TextureDimension.Cube,
			filterMode = FilterMode.Bilinear,
			doubleBuffered = true,
			material = material,
			shaderPass = pass,
			initializationMode = CustomRenderTextureUpdateMode.OnLoad,
			initializationColor = Color.clear,
			updateMode = CustomRenderTextureUpdateMode.Realtime
		};
		AssetDatabase.CreateAsset(crt, folder + name + ".asset");
		return crt;
	}

	private const int triangleCount = 1024;
	private const int figureCount = 4096;

	[MenuItem("Tools/Sky Fluid/Setup triangles")]
	private static void SetupTriangles()
	{
		var velocity = AssetDatabase.LoadAssetAtPath<CustomRenderTexture>(folder + "SkyVelocity.asset");
		var color = AssetDatabase.LoadAssetAtPath<CustomRenderTexture>(folder + "SkyColor.asset");

		var sim = new Material(Shader.Find("CustomRenderTexture/SkyParticlesSim"));
		sim.SetTexture("_Vel", velocity);
		AssetDatabase.CreateAsset(sim, folder + "SkyParticlesSim.mat");

		// two pixels for a particle, the same size is in SkyParticles.cginc. A place on the sky needs whole floats
		var state = CreateState("SkyParticles", 64, 32, sim, 0);

		var material = new Material(Shader.Find("Graffiti/SkyParticles"));
		material.SetTexture("_State", state);
		material.SetTexture("_Sky", color);
		AssetDatabase.CreateAsset(material, folder + "SkyParticles.mat");

		CreateObject("SkyTriangles", CreateTriangles("SkyTriangles", triangleCount), material);
	}

	private static CustomRenderTexture CreateState(string name, int width, int height, Material material, int pass)
	{
		var state = new CustomRenderTexture(width, height, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
		{
			filterMode = FilterMode.Point,
			doubleBuffered = true,
			material = material,
			shaderPass = pass,
			initializationMode = CustomRenderTextureUpdateMode.OnLoad,
			initializationColor = Color.clear,
			updateMode = CustomRenderTextureUpdateMode.Realtime
		};
		AssetDatabase.CreateAsset(state, folder + name + ".asset");
		return state;
	}

	private static void CreateObject(string name, Mesh mesh, Material material)
	{
		var old = GameObject.Find(name);
		if (old != null) Undo.DestroyObjectImmediate(old);
		var created = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
		created.GetComponent<MeshFilter>().sharedMesh = mesh;
		var renderer = created.GetComponent<MeshRenderer>();
		renderer.sharedMaterial = material;
		renderer.shadowCastingMode = ShadowCastingMode.Off;
		renderer.receiveShadows = false;
		renderer.lightProbeUsage = LightProbeUsage.Off;
		renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
		Undo.RegisterCreatedObjectUndo(created, name);

		AssetDatabase.SaveAssets();
		EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
		Debug.Log(name + ": ready");
	}

	// A vertex is one whole number: 2 bits for the corner, the rest is the number of the particle
	private static Mesh CreateTriangles(string name, int count)
	{
		var vertices = new uint[count * 3];
		var indices = new ushort[count * 3];
		for (int i = 0; i < vertices.Length; i++)
		{
			vertices[i] = (uint)(i / 3 << 2 | i % 3);
			indices[i] = (ushort)i;
		}
		// the sky is seen from everywhere
		var bounds = new Bounds(Vector3.zero, Vector3.one * 10000);
		var mesh = new Mesh();
		mesh.SetVertexBufferParams(vertices.Length, new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.UInt32, 1));
		mesh.SetVertexBufferData(vertices, 0, 0, vertices.Length);
		mesh.SetIndexBufferParams(indices.Length, IndexFormat.UInt16);
		mesh.SetIndexBufferData(indices, 0, 0, indices.Length);
		mesh.subMeshCount = 1;
		var part = new SubMeshDescriptor(0, indices.Length) { bounds = bounds, vertexCount = vertices.Length };
		mesh.SetSubMesh(0, part, MeshUpdateFlags.DontRecalculateBounds);
		mesh.bounds = bounds;
		AssetDatabase.CreateAsset(mesh, folder + name + ".asset");
		return mesh;
	}

	// The figures from the paint, one triangle for each
	[MenuItem("Tools/Sky Fluid/Setup figures")]
	private static void SetupFigures()
	{
		var sim = AssetDatabase.LoadAssetAtPath<Material>(folder + "SkyFluidSim.mat");
		var state = CreateState("SkyDrops", 48, figureCount / 16 + 1, sim, 2);

		var material = new Material(Shader.Find("Graffiti/SkyDrops"));
		material.SetTexture("_State", state);
		material.SetTexture("_Shapes", AssetDatabase.LoadAssetAtPath<Material>("Assets/Shaders/1/R.mat").GetTexture("_Shapes"));
		AssetDatabase.CreateAsset(material, folder + "SkyDrops.mat");

		CreateObject("SkyDrops", CreateTriangles("SkyDropsMesh", figureCount), material);
	}

	private static double testStart;

	// рисует пробные мазки прямо в редакторе, без шлема
	[MenuItem("Tools/Sky Fluid/Test strokes")]
	private static void Test()
	{
		testStart = EditorApplication.timeSinceStartup;
		EditorApplication.update -= TestStep;
		EditorApplication.update += TestStep;
	}

	private static readonly Vector4[] rot = new Vector4[8];
	private static readonly Vector4[] rotPrev = new Vector4[8];
	private static readonly Color[] col = new Color[8];

	private static void TestStep()
	{
		var sim = AssetDatabase.LoadAssetAtPath<Material>(folder + "SkyFluidSim.mat");
		var t = (float)(EditorApplication.timeSinceStartup - testStart);
		var alpha = t < 8 ? 0.5f : 0;
		rot.CopyTo(rotPrev, 0);
		rot[0] = new Vector4(-0.4f + Mathf.Sin(t * 2.1f) * 0.4f, Mathf.Sin(t * 1.3f) * 1.2f);
		rot[1] = new Vector4(-0.5f + Mathf.Cos(t * 1.7f) * 0.4f, 1.5f + Mathf.Cos(t * 1.1f) * 1.2f);
		rot[2] = new Vector4(-0.3f + Mathf.Sin(t * 1.5f) * 0.5f, -1.5f + Mathf.Sin(t * 0.9f + 2) * 1.2f);
		col[0] = new Color(1, 0.35f, 0.1f, alpha);
		col[1] = new Color(0.1f, 0.8f, 0.95f, alpha);
		col[2] = new Color(1.4f, 1, 1.3f, alpha);
		if (t < 0.1f) rot.CopyTo(rotPrev, 0);
		sim.SetVectorArray("_Rot", rot);
		sim.SetVectorArray("_RotPrev", rotPrev);
		sim.SetColorArray("_Col", col);
		EditorApplication.QueuePlayerLoopUpdate();
		SceneView.RepaintAll();
		if (t > 60) EditorApplication.update -= TestStep;
	}
}
#endif
