#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

public static class GraffitiPassesSetup
{
	// The mark camera and its zones stand far below the canvas, so the cameras do not see each other's zones
	private static readonly Vector3 markOffset = Vector3.down * 40;

	[MenuItem("Tools/Graffiti/Setup passes")]
	private static void Setup()
	{
		var canvas = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/Textures/Render.renderTexture");
		canvas.Release();
		canvas.antiAliasing = 1;
		EditorUtility.SetDirty(canvas);

		var markTexture = new RenderTexture(3840, 2160, GraphicsFormat.R8_UNorm, GraphicsFormat.None);
		markTexture.filterMode = FilterMode.Bilinear;
		markTexture.wrapMode = TextureWrapMode.Clamp;
		AssetDatabase.CreateAsset(markTexture, "Assets/Textures/Mark.renderTexture");

		var mesh = MergeZones();
		var paintMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Shaders/1/R.mat");
		var markMaterial = new Material(Shader.Find("Graffiti/Mark"));
		for (int i = 0; i < 8; i++)
			markMaterial.SetTexture("_TrafTex" + i, paintMaterial.GetTexture("_TrafTex" + i));
		AssetDatabase.CreateAsset(markMaterial, "Assets/Shaders/1/M.mat");

		var view = AssetDatabase.LoadAssetAtPath<Material>("Assets/Shaders/1/V.mat");
		view.SetTexture("_MarkTex", markTexture);
		EditorUtility.SetDirty(view);

		var paintCamera = GameObject.Find("RenderCamera").GetComponent<Camera>();
		var markCamera = Copy(paintCamera.gameObject, "MarkCamera").GetComponent<Camera>();
		markCamera.targetTexture = markTexture;
		var markQuad = Copy(GameObject.Find("RenderQuad"), "MarkQuad").GetComponent<MeshRenderer>();

		CreateZones("PaintZones", mesh, paintMaterial, Vector3.zero);
		CreateZones("MarkZones", mesh, markMaterial, markOffset);
		Undo.DestroyObjectImmediate(GameObject.Find("SprayZones"));
		Undo.DestroyObjectImmediate(GameObject.Find("ClearZones"));

		var graffiti = new SerializedObject(Object.FindObjectOfType<Graffiti>());
		graffiti.FindProperty("markMaterial").objectReferenceValue = markMaterial;
		graffiti.FindProperty("markMeshRenderer").objectReferenceValue = markQuad;
		graffiti.FindProperty("paintCamera").objectReferenceValue = paintCamera;
		graffiti.FindProperty("markCamera").objectReferenceValue = markCamera;
		graffiti.ApplyModifiedProperties();

		AssetDatabase.SaveAssets();
		EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
		Debug.Log("Graffiti passes: ready");
	}

	private const int maxSteps = 24;

	[MenuItem("Tools/Graffiti/Setup smooth strokes")]
	private static void SetupStrokes()
	{
		var mesh = StepZones();
		var paint = GameObject.Find("PaintZones");
		Undo.RecordObject(paint.GetComponent<MeshFilter>(), "Smooth strokes");
		paint.GetComponent<MeshFilter>().sharedMesh = mesh;

		// 20 meters above the canvas is the visible wall
		CreateZones("PreviewZones", mesh, paint.GetComponent<MeshRenderer>().sharedMaterial, new Vector3(0, 20, -0.002f));
		var preview = GameObject.Find("PreviewZones");
		preview.layer = 0;

		var graffiti = new SerializedObject(Object.FindObjectOfType<Graffiti>());
		graffiti.FindProperty("previewRenderer").objectReferenceValue = preview.GetComponent<MeshRenderer>();
		graffiti.ApplyModifiedProperties();

		AssetDatabase.SaveAssets();
		EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
		Debug.Log("Graffiti smooth strokes: ready");
	}

	// All sprays of step 0, then all sprays of step 1...: two colors in one place are mixed evenly
	private static Mesh StepZones()
	{
		var zones = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/3D/SprayZones.asset");
		var parts = new CombineInstance[maxSteps];
		for (int step = 0; step < maxSteps; step++)
		{
			var part = Object.Instantiate(zones);
			var colors = part.colors32;
			for (int i = 0; i < colors.Length; i++) colors[i].g = (byte)step;
			part.colors32 = colors;
			parts[step].mesh = part;
			parts[step].transform = Matrix4x4.identity;
		}
		var mesh = new Mesh();
		mesh.CombineMeshes(parts);
		mesh.bounds = zones.bounds;
		AssetDatabase.CreateAsset(mesh, "Assets/3D/PaintZones.asset");
		return mesh;
	}

	private static Mesh MergeZones()
	{
		var parts = new CombineInstance[8];
		for (int i = 0; i < parts.Length; i++)
		{
			parts[i].mesh = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/3D/CircleMesh (" + i + ").asset");
			parts[i].transform = Matrix4x4.identity;
		}
		var mesh = new Mesh();
		mesh.CombineMeshes(parts);
		// vertices are moved in the shader, so the bounds are the canvas itself
		mesh.bounds = new Bounds(new Vector3(0, 4.5f, 0), new Vector3(16, 9, 1));
		AssetDatabase.CreateAsset(mesh, "Assets/3D/SprayZones.asset");
		return mesh;
	}

	private static GameObject Copy(GameObject source, string name)
	{
		var copy = Object.Instantiate(source, source.transform.position + markOffset, source.transform.rotation);
		copy.name = name;
		Undo.RegisterCreatedObjectUndo(copy, name);
		return copy;
	}

	private static void CreateZones(string name, Mesh mesh, Material material, Vector3 position)
	{
		var zones = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
		zones.layer = 25;
		zones.transform.position = position;
		zones.GetComponent<MeshFilter>().sharedMesh = mesh;
		var renderer = zones.GetComponent<MeshRenderer>();
		renderer.sharedMaterial = material;
		renderer.shadowCastingMode = ShadowCastingMode.Off;
		renderer.receiveShadows = false;
		Undo.RegisterCreatedObjectUndo(zones, name);
	}
}
#endif
