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
