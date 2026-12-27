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
		markMaterial.SetTexture("_Hands", paintMaterial.GetTexture("_Hands"));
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

	private const int maxSteps = 12;
	private const int slots = 16;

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

	[MenuItem("Tools/Graffiti/Setup stencil cameras")]
	private static void SetupStencilCameras()
	{
		var all = Object.FindObjectsOfType<Camera>(true);
		var source = System.Array.Find(all, c => c.name == "Camera (0)" || c.name == "SlotCamera (0)");

		var old = GameObject.Find("StencilCameras");
		var parent = new GameObject("StencilCameras").transform;
		Undo.RegisterCreatedObjectUndo(parent.gameObject, "Stencil cameras");
		var graffiti = new SerializedObject(Object.FindObjectOfType<Graffiti>());
		CreateCameras(graffiti.FindProperty("slotCameras"), source, parent, "SlotCamera", "Slots", 4);
		CreateCameras(graffiti.FindProperty("handCameras"), source, parent, "HandCamera", "Hands", 4);
		graffiti.ApplyModifiedProperties();

		// first the stencils, then the canvas
		var paintCamera = GameObject.Find("RenderCamera").GetComponent<Camera>();
		Undo.RecordObject(paintCamera, "Stencil cameras");
		paintCamera.depth = 1;

		// the old ones: a camera and a texture for every spray
		foreach (var camera in all)
			if (camera.name.StartsWith("Camera (") || camera.name.StartsWith("SlotCamera") || camera.name.StartsWith("HandCamera"))
				Undo.DestroyObjectImmediate(camera.gameObject);
		if (old != null) Undo.DestroyObjectImmediate(old);
		for (int i = 0; i < 8; i++) AssetDatabase.DeleteAsset("Assets/Shaders/Trafaret/TR " + i + ".renderTexture");

		EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
		Debug.Log("Graffiti stencil cameras: ready");
	}

	// side x side cameras, each one has its own square in the texture
	private static void CreateCameras(SerializedProperty list, Camera source, Transform parent, string name, string texture, int side)
	{
		var shots = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/Shaders/Trafaret/" + texture + ".renderTexture");
		// 512 pixels for a shot
		shots.Release();
		shots.width = side * 512;
		shots.height = side * 512;
		EditorUtility.SetDirty(shots);
		list.arraySize = side * side;
		for (int i = 0; i < side * side; i++)
		{
			var camera = new GameObject(name + " (" + i + ")").AddComponent<Camera>();
			camera.CopyFrom(source);
			camera.transform.SetParent(parent);
			camera.targetTexture = shots;
			camera.rect = new Rect(i % side / (float)side, i / side / (float)side, 1f / side, 1f / side);
			camera.aspect = 1;
			camera.allowHDR = false;
			camera.allowMSAA = false;
			camera.depth = 0;
			camera.enabled = false;
			list.GetArrayElementAtIndex(i).objectReferenceValue = camera;
		}
	}

	// All sprays of step 0, then all sprays of step 1...: two colors in one place are mixed evenly
	private static Mesh StepZones()
	{
		var zones = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/3D/SprayZones.asset");
		// the zones of 8 slots are in the asset, the other 8 are the same
		var parts = new CombineInstance[maxSteps * slots / 8];
		for (int i = 0; i < parts.Length; i++)
		{
			var part = Object.Instantiate(zones);
			var colors = part.colors32;
			for (int j = 0; j < colors.Length; j++)
			{
				colors[j].r += (byte)(i % (slots / 8) * 8);
				colors[j].g = (byte)(i / (slots / 8));
			}
			part.colors32 = colors;
			parts[i].mesh = part;
			parts[i].transform = Matrix4x4.identity;
		}
		var mesh = new Mesh();
		mesh.CombineMeshes(parts);
		AddDrops(mesh);
		mesh.bounds = zones.bounds;
		AssetDatabase.CreateAsset(mesh, "Assets/3D/PaintZones.asset");
		return mesh;
	}

	// Triangles for the drops: x is the number of the drop, y is the corner, r is the slot, b tells a drop from a zone.
	// All the slots of the drop 0, then all the slots of the drop 1...
	private static void AddDrops(Mesh mesh)
	{
		const int drops = 512;
		var vertices = new System.Collections.Generic.List<Vector3>(mesh.vertices);
		var colors = new System.Collections.Generic.List<Color32>(mesh.colors32);
		var triangles = new System.Collections.Generic.List<int>(mesh.triangles);
		for (int drop = 0; drop < drops; drop++)
			for (byte slot = 0; slot < slots; slot++)
				for (int corner = 0; corner < 3; corner++)
				{
					triangles.Add(vertices.Count);
					vertices.Add(new Vector3(drop, corner, 0));
					colors.Add(new Color32(slot, 0, 255, 0));
				}
		mesh.Clear();
		mesh.SetVertices(vertices);
		mesh.SetColors(colors);
		mesh.SetTriangles(triangles, 0);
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
