#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public static class DropsMenuSetup
{
	private const string folder = "Assets/Shaders/Menu/";

	private static readonly List<Vector3> vertices = new List<Vector3>();
	private static readonly List<Vector2> corners = new List<Vector2>();
	private static readonly List<Vector4> data = new List<Vector4>();
	private static readonly List<Vector2> angles = new List<Vector2>();
	private static readonly List<int> triangles = new List<int>();

	[MenuItem("Tools/Graffiti/Setup drops menu")]
	private static void Setup()
	{
		var shapes = ImportShapes();
		var mesh = CreateMesh();

		var material = AssetDatabase.LoadAssetAtPath<Material>(folder + "SprayMenu.mat");
		if (material == null)
		{
			material = new Material(Shader.Find("Graffiti/SprayMenu"));
			AssetDatabase.CreateAsset(material, folder + "SprayMenu.mat");
		}
		material.SetTexture("_Shapes", shapes);
		EditorUtility.SetDirty(material);
		// the same figures fly to the wall
		var paint = AssetDatabase.LoadAssetAtPath<Material>("Assets/Shaders/1/R.mat");
		paint.SetTexture("_Shapes", shapes);
		EditorUtility.SetDirty(paint);

		// GrainPicker is the menu that was before this one
		foreach (var old in Object.FindObjectsOfType<Transform>(true))
			if (old != null && (old.name == "SprayMenu" || old.name == "GrainPicker")) Undo.DestroyObjectImmediate(old.gameObject);

		var menu = new GameObject("SprayMenu", typeof(MeshFilter), typeof(MeshRenderer));
		menu.GetComponent<MeshFilter>().sharedMesh = mesh;
		var renderer = menu.GetComponent<MeshRenderer>();
		renderer.sharedMaterial = material;
		renderer.shadowCastingMode = ShadowCastingMode.Off;
		renderer.receiveShadows = false;
		menu.SetActive(false);
		Undo.RegisterCreatedObjectUndo(menu, "Drops menu");

		foreach (var spray in Object.FindObjectsOfType<Spray>(true))
		{
			var fields = new SerializedObject(spray);
			fields.FindProperty("menu").objectReferenceValue = menu.transform;
			fields.FindProperty("menuMaterial").objectReferenceValue = material;
			fields.ApplyModifiedProperties();
		}

		AssetDatabase.SaveAssets();
		EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
		Debug.Log("Graffiti drops menu: ready");
	}

	// 32 figures in one line of the picture become 32 layers
	private static Texture ImportShapes()
	{
		const string path = folder + "DropShapes.png";
		var importer = (TextureImporter)AssetImporter.GetAtPath(path);
		importer.textureType = TextureImporterType.Default;
		importer.textureShape = TextureImporterShape.Texture2DArray;
		var settings = new TextureImporterSettings();
		importer.ReadTextureSettings(settings);
		settings.flipbookColumns = 32;
		settings.flipbookRows = 1;
		importer.SetTextureSettings(settings);
		importer.sRGBTexture = false;
		importer.mipmapEnabled = true;
		importer.wrapMode = TextureWrapMode.Clamp;
		importer.filterMode = FilterMode.Trilinear;
		importer.anisoLevel = 8;
		importer.maxTextureSize = 8192;
		importer.textureCompression = TextureImporterCompression.Uncompressed;
		SetFormat(importer, "Standalone", BuildTarget.StandaloneWindows64, TextureImporterFormat.BC5, TextureImporterFormat.RGBA32);
		SetFormat(importer, "Android", BuildTarget.Android, TextureImporterFormat.EAC_RG, TextureImporterFormat.ASTC_4x4);
		importer.SaveAndReimport();
		return AssetDatabase.LoadAssetAtPath<Texture2DArray>(path);
	}

	// Two channels are enough, the other format is for a platform that does not take them
	private static void SetFormat(TextureImporter importer, string platform, BuildTarget target, TextureImporterFormat format, TextureImporterFormat other)
	{
		if (!TextureImporter.IsPlatformTextureFormatValid(TextureImporterType.Default, target, format)) format = other;
		importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
		{
			name = platform,
			overridden = true,
			maxTextureSize = 8192,
			format = format
		});
	}

	// The order of the figures is the order of drawing
	private static Mesh CreateMesh()
	{
		vertices.Clear();
		corners.Clear();
		data.Clear();
		angles.Clear();
		triangles.Clear();
		var random = new System.Random(7);

		// the row behind the panel, 8 places of 3 figures, from far to near
		for (int place = 7; place >= 0; place--)
			for (int i = 0; i < 3; i++) Quad(Vector3.zero, new Vector4(4, place * 3 + i, 0, 0), Vector2.zero);

		Quad(Vector3.zero, Vector4.zero, Vector2.zero);

		for (int i = 0; i < 6; i++) Quad(Vector3.zero, new Vector4(1, i, 0, 0), Vector2.zero);
		AddDrops(random);
		// the lines of the stable place are over the drops
		Quad(Vector3.zero, new Vector4(7, 0, 0, 0), Vector2.zero);
		var turns = new[] { 0, 10.5f, 14.5f, 18.5f, 22, -10.5f, -16.5f, -22 };
		for (int i = 0; i < turns.Length; i++) Quad(new Vector3(turns[i], 0, 0), new Vector4(3, i, 0, 0), Vector2.zero);

		AddCone();

		// the row in front of the panel
		for (int place = 7; place >= 0; place--)
			for (int i = 0; i < 3; i++) Quad(Vector3.zero, new Vector4(4, place * 3 + i, 1, 0), Vector2.zero);

		// the cursor
		Quad(Vector3.zero, new Vector4(6, 0, 0, 0), Vector2.zero);

		const string path = "Assets/3D/SprayMenu.asset";
		var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
		bool isNew = mesh == null;
		if (isNew) mesh = new Mesh();
		mesh.Clear();
		mesh.SetVertices(vertices);
		mesh.SetUVs(0, corners);
		mesh.SetUVs(1, data);
		mesh.SetUVs(2, angles);
		mesh.SetTriangles(triangles, 0);
		// the cone goes far from the panel
		mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 20);
		if (isNew) AssetDatabase.CreateAsset(mesh, path);
		EditorUtility.SetDirty(mesh);
		return mesh;
	}

	// Any first drops are spread evenly: every next one goes into the biggest hole.
	// x is the way from the center, y is the angle from the middle of the zone
	private static void AddDrops(System.Random random)
	{
		var places = new List<Vector2>();
		for (float gap = 0.27f; gap > 0.02f && places.Count < 220; gap *= 0.88f)
			for (int i = 0; i < 500 && places.Count < 220; i++)
			{
				float r = Mathf.Sqrt(Mathf.Lerp(0.42f * 0.42f, 0.97f * 0.97f, (float)random.NextDouble()));
				float angle = ((float)random.NextDouble() - 0.5f) * 60;
				if (r * Mathf.Sin((30 - Mathf.Abs(angle)) * Mathf.Deg2Rad) < 0.07f) continue;
				var place = new Vector2(Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad)) * r;
				if (places.Exists(p => (p - place).magnitude < gap)) continue;
				var numbers = new Vector4(2, places.Count, (float)random.NextDouble(), 0.12f + 0.88f * (float)random.NextDouble());
				Quad(new Vector3(r, angle, 0), numbers, new Vector2((float)random.NextDouble(), (float)random.NextDouble()) * Mathf.PI * 2);
				places.Add(place);
			}
	}

	private static void AddCone()
	{
		const int sides = 48;
		for (int i = 0; i < sides; i++)
			for (int j = 0; j < 3; j++)
			{
				triangles.Add(vertices.Count);
				vertices.Add(new Vector3(j == 0 ? 0 : 1, (i + (j == 2 ? 1 : 0)) / (float)sides, 0));
				corners.Add(Vector2.zero);
				data.Add(new Vector4(5, 0, 0, 0));
				angles.Add(Vector2.zero);
			}
	}

	private static void Quad(Vector3 position, Vector4 numbers, Vector2 turn)
	{
		int first = vertices.Count;
		for (int i = 0; i < 4; i++)
		{
			vertices.Add(position);
			corners.Add(new Vector2(i % 2 * 2 - 1, i / 2 * 2 - 1));
			data.Add(numbers);
			angles.Add(turn);
		}
		triangles.AddRange(new[] { first, first + 2, first + 1, first + 1, first + 2, first + 3 });
	}
}
#endif
