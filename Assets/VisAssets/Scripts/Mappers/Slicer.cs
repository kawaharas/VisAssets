using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using VisAssets.SciVis.Structured.Common;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace VisAssets.SciVis.Structured.Slicer
{
	using FieldType   = DataElement.FieldType;
	using ModuleState = Activation.ModuleState;

	// =========================================================================
	// Editor Extension
	// =========================================================================
#if UNITY_EDITOR
	[CustomEditor(typeof(Slicer))]
	public class SlicerEditor : Editor
	{
		SerializedProperty mode;
		SerializedProperty axis;
		SerializedProperty slice;
		SerializedProperty shift;
		SerializedProperty alphaCutoff;
		SerializedProperty builtinMaterial;
		SerializedProperty urpMaterial;

		private void OnEnable()
		{
			mode            = serializedObject.FindProperty("filterMode");
			axis            = serializedObject.FindProperty("sliceHelper.axis");
			slice           = serializedObject.FindProperty("sliceHelper.slice");
			shift           = serializedObject.FindProperty("shift");
			alphaCutoff     = serializedObject.FindProperty("alphaCutoff");
			builtinMaterial = serializedObject.FindProperty("builtinMaterial");
			urpMaterial     = serializedObject.FindProperty("urpMaterial");
		}

		public override void OnInspectorGUI()
		{
			var slicer = target as Slicer;

			if (slicer == null) return;

			serializedObject.Update();

			GUILayout.Space(5f);

			EditorGUI.BeginChangeCheck();

			if (mode != null) EditorGUILayout.PropertyField(mode, new GUIContent("Filter Mode"), true);

			if (EditorGUI.EndChangeCheck())
			{
				Undo.RecordObject(target, "Slicer");
				serializedObject.ApplyModifiedProperties();
				slicer.SetMode(mode.enumValueIndex);
				EditorUtility.SetDirty(target);
			}

			GUILayout.Space(5f);

			EditorGUI.BeginChangeCheck();

			if (axis != null) EditorGUILayout.IntSlider(axis, 0, 2, new GUIContent("Axis: "));

			if (EditorGUI.EndChangeCheck())
			{
				Undo.RecordObject(target, "Slicer");
				serializedObject.ApplyModifiedProperties();
				slicer.SetAxis(axis.intValue);
				EditorUtility.SetDirty(target);
			}

			GUILayout.Space(5f);

			EditorGUI.BeginChangeCheck();

			if (slice != null) EditorGUILayout.Slider(slice, 0f, 1f, new GUIContent("Slice: "));

			if (EditorGUI.EndChangeCheck())
			{
				Undo.RecordObject(target, "Slicer");
				serializedObject.ApplyModifiedProperties();
				slicer.SetSlice(slice.floatValue);
				EditorUtility.SetDirty(target);
			}

			GUILayout.Space(5f);

			EditorGUI.BeginChangeCheck();

			if (shift != null) EditorGUILayout.Slider(shift, 0f, 1f, new GUIContent("Color Shift: "));

			if (EditorGUI.EndChangeCheck())
			{
				Undo.RecordObject(target, "Slicer");
				serializedObject.ApplyModifiedProperties();
				slicer.SetColorShift(shift.floatValue);
				EditorUtility.SetDirty(target);
			}

			GUILayout.Space(5f);

			EditorGUI.BeginChangeCheck();

			if (alphaCutoff != null)
			{
				EditorGUILayout.PropertyField(alphaCutoff, new GUIContent("Alpha Cutoff"));
			}

			if (EditorGUI.EndChangeCheck())
			{
				Undo.RecordObject(target, "Slicer");
				serializedObject.ApplyModifiedProperties();
				slicer.UpdateAlphaCutoff();
				EditorUtility.SetDirty(target);
			}

			GUILayout.Space(5f);

			EditorGUI.BeginChangeCheck();

			EditorGUILayout.PropertyField(builtinMaterial, new GUIContent("Built-in Material"));

			GUILayout.Space(5f);

			EditorGUILayout.PropertyField(urpMaterial, new GUIContent("URP Material"));

			if (EditorGUI.EndChangeCheck())
			{
				Undo.RecordObject(target, "Slicer");
				serializedObject.ApplyModifiedProperties();
				slicer.UpdateMaterialShader();
				EditorUtility.SetDirty(target);
			}

			GUILayout.Space(5f);

			EditorGUILayout.PropertyField(serializedObject.FindProperty("UIPrefab"), new GUIContent("UI Prefab"));

			GUILayout.Space(5f);

			serializedObject.ApplyModifiedProperties();
		}
	}
#endif

	// =========================================================================
	// Main Class
	// =========================================================================
	/// <summary>
	/// Mapper module that extracts a 2D cross-section from a 3D scalar field, mapping the data
	/// onto a dynamically generated texture and an intersecting plane mesh.
	/// Accurately maintains non-uniform physical distances (RECTILINEAR grid structure).
	/// </summary>
	public class Slicer : MapperModuleTemplate
	{
		private static readonly ProfilerMarker TotalMarker = new ProfilerMarker("Slicer.Total");
		private static readonly ProfilerMarker OnValidateMarker = new ProfilerMarker("Slicer.OnValidate");
		private static readonly ProfilerMarker MaterialShaderMarker = new ProfilerMarker("Slicer.MaterialShader");
		private static readonly ProfilerMarker AlphaCutoffMarker = new ProfilerMarker("Slicer.AlphaCutoff");
		private static readonly ProfilerMarker AssignTextureMarker = new ProfilerMarker("Slicer.AssignTexture");
		private static readonly ProfilerMarker PrepareBuffersMarker = new ProfilerMarker("Slicer.PrepareBuffers");
		private static readonly ProfilerMarker SampleColorVerticesMarker = new ProfilerMarker("Slicer.SampleColorVertices");
		private static readonly ProfilerMarker SetPixelsMarker = new ProfilerMarker("Slicer.SetPixels");
		private static readonly ProfilerMarker ApplyMarker = new ProfilerMarker("Slicer.Apply");
		private static readonly ProfilerMarker IndicesMarker = new ProfilerMarker("Slicer.Indices");
		private static readonly ProfilerMarker UVMarker = new ProfilerMarker("Slicer.UV");
		private static readonly ProfilerMarker MeshMarker = new ProfilerMarker("Slicer.Mesh");
		private static readonly ProfilerMarker NormalsMarker = new ProfilerMarker("Slicer.Normals");
		private static readonly ProfilerMarker BoundsMarker = new ProfilerMarker("Slicer.Bounds");

		public enum FILTER_MODE
		{
			TRILINEAR,
			BILINEAR,
			POINT
		};

		[SerializeField]
		public SliceHelper sliceHelper = new SliceHelper();

		[SerializeField] private Material builtinMaterial;
		[SerializeField] private Material urpMaterial;

		[Range(0f, 1f)]
		public float alphaCutoff = 0.01f;
		[SerializeField]
		public FILTER_MODE filterMode;
		[SerializeField, Range(0, 1f)]
		public float shift;

		[SerializeField]
		public int[] dims;
		[SerializeField]
		public DataElement element;

		List<Vector3> vertices;
		List<Vector3> normals;
		List<Color>   colors;
		List<int>     triangles;
		List<Vector2> texture_uv;
		private Material instancedMaterial;
		private GameObject syncedPanel;
		private int syncedAxis;
		private float syncedSlice;

		Mesh sliceMesh;
		private int topologyWidth;
		private int topologyHeight;
		Texture2D texture;
		Color[]   texcolor;
		public int tri_idx = 0;

#if UNITY_EDITOR
		protected override void Reset()
		{
			base.Reset();
		}
#endif

		public override void InitModule()
		{
			vertices   = new List<Vector3>();
			normals    = new List<Vector3>();
			colors     = new List<Color>();
			triangles  = new List<int>();
			texture_uv = new List<Vector2>();
			topologyWidth = topologyHeight = 0;

			filterMode = FILTER_MODE.TRILINEAR;

			if (sliceHelper == null) sliceHelper = new SliceHelper();
			sliceHelper.Init();

			var meshFilter = GetComponent<MeshFilter>();
			if (meshFilter != null) meshFilter.hideFlags = HideFlags.HideInInspector;

			var meshRenderer = GetComponent<MeshRenderer>();
			if (meshRenderer != null) meshRenderer.hideFlags = HideFlags.HideInInspector;

			UpdateMaterialShader();
		}

		public override int BodyFunc()
		{
			return TryCalc() ? 1 : 0;
		}

		public override void IdleFunc()
		{
		}

		public override void SetParameters()
		{
		}

		public override void GetParameters()
		{
		}

		public override void ReSetParameters()
		{
			element = pdf != null && pdf.dataLoaded && pdf.elements != null && pdf.elements.Length > 0
				? pdf.elements[0] : null;
			dims = element?.dims;

			if (sliceHelper == null) sliceHelper = new SliceHelper();
			if (!HasValidInput())
			{
				ClearSlice();
				return;
			}
			sliceHelper.Reset(element);
		}

		private void LateUpdate()
		{
			// The mapper update is skipped when the parent no longer has loaded data.
			if (element != null && (!IsDataLoadedToParent() || pdf.elements == null ||
				pdf.elements.Length == 0 || pdf.elements[0] != element))
			{
				element = null;
				dims = null;
				ClearSlice();
			}
			else if (sliceMesh != null && !HasValidInput())
				ClearSlice();

			if (UIPanel == null || !UIPanel.activeInHierarchy)
			{
				syncedPanel = null;
				return;
			}

			// The base Start creates the panel after InitModule, even before data is loaded.
			if (sliceHelper != null &&
				(syncedPanel != UIPanel || syncedAxis != sliceHelper.axis || syncedSlice != sliceHelper.slice))
				ResetUI();
		}

		public override void ResetUI()
		{
			if (UIPanel == null || sliceHelper == null) return;

			foreach (var selector in UIPanel.GetComponentsInChildren<UI.AxisSelector>(true))
			{
				var label = selector.transform.Find("Label")?.GetComponent<Text>();
				int axis = label?.text switch
				{
					"I" => 0,
					"J" => 1,
					"K" => 2,
					_ => -1
				};
				if (axis >= 0 && selector.TryGetComponent(out Toggle toggle))
					toggle.SetIsOnWithoutNotify(axis == sliceHelper.axis);
			}

			var sliceSelector = UIPanel.GetComponentInChildren<UI.SliceSelector>(true);
			if (sliceSelector != null)
			{
				if (sliceSelector.TryGetComponent(out Slider slider))
					slider.SetValueWithoutNotify(sliceHelper.slice);

				string text = sliceHelper.slice.ToString();
				if (sliceSelector.inputField != null && sliceSelector.inputField.TryGetComponent(out InputField input))
					input.SetTextWithoutNotify(text);
				if (sliceSelector.placeholder != null && sliceSelector.placeholder.TryGetComponent(out Text placeholder))
					placeholder.text = text;
			}

			syncedPanel = UIPanel;
			syncedAxis = sliceHelper.axis;
			syncedSlice = sliceHelper.slice;
		}

		private void OnDestroy()
		{
			if (sliceMesh != null) Destroy(sliceMesh);
			if (instancedMaterial != null) Destroy(instancedMaterial);
			if (texture != null) Destroy(texture);
		}

		void OnValidate()
		{
			using var scope = OnValidateMarker.Auto();
			if (!IsDataLoadedToParent()) return;

			if (sliceHelper != null) sliceHelper.Validate();

			UpdateMaterialShader();

			if (activation != null) activation.SetParameterChanged(ModuleState.PARAMETER_CHANGED);
		}

		/// <summary>
		/// Updates or creates the shared material used by the Slicer based on the active render pipeline.
		/// Clones the target material so that dynamic texture assignment doesn't affect the project asset.
		/// </summary>
		public void UpdateMaterialShader()
		{
			using var scope = MaterialShaderMarker.Auto();
			var meshRenderer = GetComponent<MeshRenderer>();
			if (meshRenderer == null) return;

			var pipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline ?? UnityEngine.QualitySettings.renderPipeline;
			bool isURP = pipeline != null;

			Material targetBaseMaterial = isURP ? urpMaterial : builtinMaterial;

			if (targetBaseMaterial == null) return;

			if (instancedMaterial != null)
			{
				if (Application.isPlaying) Destroy(instancedMaterial);
				else DestroyImmediate(instancedMaterial);
			}

			instancedMaterial = new Material(targetBaseMaterial);
			meshRenderer.sharedMaterial = instancedMaterial;

			UpdateAlphaCutoff();
			AssignTextureToMaterial();
		}

		/// <summary>
		/// Updates only the alpha cutoff value of the instanced material.
		/// </summary>
		public void UpdateAlphaCutoff()
		{
			using var scope = AlphaCutoffMarker.Auto();
			if (instancedMaterial != null && instancedMaterial.HasProperty("_Cutoff"))
			{
				instancedMaterial.SetFloat("_Cutoff", alphaCutoff);
			}
		}

		/// <summary>
		/// Assigns the generated dynamic texture to the instanced material, handling URP's _BaseMap difference.
		/// </summary>
		private void AssignTextureToMaterial()
		{
			using var scope = AssignTextureMarker.Auto();
			if (instancedMaterial == null || texture == null) return;

			instancedMaterial.mainTexture = texture;
			instancedMaterial.mainTexture.wrapMode = TextureWrapMode.Clamp;

			// URP shaders use _BaseMap instead of _MainTex
			if (instancedMaterial.HasProperty("_BaseMap"))
			{
				instancedMaterial.SetTexture("_BaseMap", texture);
			}
		}

		Color GetColor(float level)
		{
			level += shift;
			if (level > 1f) level -= 1f;

			Color c = Color.HSVToRGB(level, 1f, 1f);
			return new Color(c.r, c.g, c.b, 1f);
		}

		public void SetMode(int mode)
		{
			filterMode = (FILTER_MODE)mode;
			if (IsDataLoadedToParent()) ParameterChanged();
		}

		public void SetAxis(int _axis)
		{
			if (sliceHelper == null) sliceHelper = new SliceHelper();
			if (sliceHelper.SetAxis(_axis))
			{
				if (IsDataLoadedToParent()) ParameterChanged();
			}
		}

		public void SetSlice(float _slice)
		{
			if (sliceHelper == null) sliceHelper = new SliceHelper();
			if (sliceHelper.SetSlice(_slice))
			{
				if (IsDataLoadedToParent()) ParameterChanged();
			}
		}

		public void SetColorShift(float _shift)
		{
			shift = _shift;
			if (IsDataLoadedToParent()) ParameterChanged();
		}

		private bool HasValidInput()
		{
			if (element == null || !element.isActive || !element.HasValues ||
				sliceHelper == null || (uint)sliceHelper.axis >= 3) return false;

			var d = element.dims;
			if (d == null || d.Length != 3 || d[0] <= 0 || d[1] <= 0 || d[2] <= 0) return false;
			long plane = (long)d[0] * d[1];
			if (plane > int.MaxValue || plane * d[2] != element.ValueCount) return false;

			var coords = element.coords;
			if (coords == null) return false;
			if (element.fieldType == FieldType.IRREGULAR)
				return coords.Length >= 4 && coords[3] != null && coords[3].Length / 3 >= element.ValueCount;

			if (element.fieldType != FieldType.UNIFORM && element.fieldType != FieldType.RECTILINEAR)
				return false;
			if (coords.Length < 3) return false;
			for (int i = 0; i < 3; i++)
				if (coords[i] == null || coords[i].Length < d[i]) return false;
			return true;
		}

		private void ClearSlice()
		{
			tri_idx = 0;
			var meshFilter = GetComponent<MeshFilter>();
			if (meshFilter != null && meshFilter.sharedMesh == sliceMesh) meshFilter.sharedMesh = null;
			if (sliceMesh != null) Destroy(sliceMesh);
			if (texture != null) Destroy(texture);
			sliceMesh = null;
			topologyWidth = topologyHeight = 0;
			texture = null;
			texcolor = null;

			// Drop large staging arrays on failure or unload without resetting UI parameters.
			vertices?.Clear();
			texture_uv?.Clear();
			triangles?.Clear();
			if (vertices != null) vertices.Capacity = 0;
			if (texture_uv != null) texture_uv.Capacity = 0;
			if (triangles != null) triangles.Capacity = 0;
		}

		public void Calc()
		{
			TryCalc();
		}

		private bool TryCalc()
		{
			using var scope = TotalMarker.Auto();
			try
			{
				if (sliceHelper == null) sliceHelper = new SliceHelper();
				if (!HasValidInput())
					throw new InvalidOperationException("Missing or inactive input, invalid grid coordinates, axis or value count.");

				if (vertices == null) InitModule();
				BuildSlice();
				return true;
			}
			catch (Exception ex)
			{
				ClearSlice();
				Debug.LogError($"Slicer: {ex.Message}");
				return false;
			}
		}

		private static bool HasFiniteSliceAxis(float[] axis, int count)
		{
			for (int i = 0; i < count; i++)
				if (float.IsNaN(axis[i]) || float.IsInfinity(axis[i])) return false;
			return true;
		}

		private void BuildSlice()
		{
			sliceHelper.GetSliceDimensions(element, out int slice_w, out int slice_h, out int slice_d);
			int pointCount = checked(slice_w * slice_h);
			int indexCount = checked((slice_w - 1) * (slice_h - 1) * 6);
			// Allow for managed staging, readable mesh/texture copies, mipmaps and GPU buffers.
			const long estimatedBytesPerPoint = 192;
			long budgetMiB = Application.platform == RuntimePlatform.Android ? 128 : 256;
			int maxSize = SystemInfo.maxTextureSize;
			if (slice_w < 2 || slice_h < 2 || slice_w > maxSize || slice_h > maxSize ||
				pointCount * estimatedBytesPerPoint > budgetMiB * 1024 * 1024)
				throw new InvalidOperationException($"Cannot render {slice_w} x {slice_h} slice. Each side must be 2..{maxSize} and the estimated slice cost within {budgetMiB} MiB.");

			int idx = sliceHelper.GetIndexOfCuttingEdge(element, out float ratio);
			if (idx < 0 || idx >= Math.Max(1, slice_d - 1) || float.IsNaN(ratio) || float.IsInfinity(ratio))
				throw new InvalidOperationException("Invalid slice interval.");

			// All axes and grid types use the same row-major connectivity and UVs for a given width and height.
			bool rebuildTopology = sliceMesh == null || topologyWidth != slice_w || topologyHeight != slice_h ||
				sliceMesh.vertexCount != pointCount || sliceMesh.subMeshCount != 1 ||
				sliceMesh.GetIndexCount(0) != indexCount || !sliceMesh.HasVertexAttribute(VertexAttribute.TexCoord0);

			using (PrepareBuffersMarker.Auto())
			{
				vertices.Clear();
				normals.Clear();
				colors.Clear();

				if (vertices.Capacity < pointCount) vertices.Capacity = pointCount;
				if (rebuildTopology)
				{
					triangles.Clear();
					texture_uv.Clear();
					if (texture_uv.Capacity < pointCount) texture_uv.Capacity = pointCount;
					if (triangles.Capacity < indexCount) triangles.Capacity = indexCount;
				}

				if (texture == null || texture.width != slice_w || texture.height != slice_h)
				{
					if (texture != null) Destroy(texture);
					texture = new Texture2D(slice_w, slice_h, TextureFormat.RGBA32, true);
				}
				if (texcolor == null || texcolor.Length != pointCount) texcolor = new Color[pointCount];
			}

			float[] values      = element.values;
			float   values_min  = element.min;
			float   values_diff = element.max - values_min;

			bool sliceX = sliceHelper.axis == 0;
			bool sliceY = sliceHelper.axis == 1;
			bool sliceZ = !sliceX && !sliceY;
			int stepX = sliceX ? 1 : 0;
			int stepY = sliceY ? 1 : 0;
			int stepZ = sliceZ ? 1 : 0;

			// X varies fastest in the volume. A single layer has no second sample.
			int nx = element.dims[0];
			int planeStride = checked(nx * element.dims[1]);
			int columnStride = sliceX ? nx : 1;
			int rowStride = sliceZ ? nx : planeStride;
			int layerStride = slice_d == 1 ? 0 : (sliceX ? 1 : (sliceY ? nx : planeStride));

			// Nonnegative strides make the last upper sample the maximum index.
			long first = (long)idx * layerStride;
			long last = checked(first + (long)(slice_h - 1) * rowStride +
				(long)(slice_w - 1) * columnStride + layerStride);
			if (first < 0 || last >= element.ValueCount)
				throw new InvalidOperationException("Slice indices exceed the input value range.");
			int baseOffset = checked((int)first);

			float inverseRatio = 1f - ratio;
			bool useEndpoints = element.fieldType != FieldType.RECTILINEAR;
			bool useFirst = useEndpoints && sliceHelper.value == sliceHelper.value_min;
			bool useLast = useEndpoints && sliceHelper.value == sliceHelper.value_max;

			using (SampleColorVerticesMarker.Auto())
			{
				// HasValidInput checked the axis lengths used by GetCoord for these grids.
				bool useAxes = element.fieldType == FieldType.UNIFORM || element.fieldType == FieldType.RECTILINEAR;
				float[] columns = null, rows = null;
				float cut = 0f;
				if (useAxes)
				{
					var coords = element.coords;
					columns = coords[sliceX ? 1 : 0];
					rows = coords[sliceZ ? 1 : 2];
					float[] axis = coords[sliceHelper.axis];
					cut = axis[idx];
					if (slice_d != 1)
					{
						cut = cut + (axis[idx + 1] - cut) * ratio;
						// Keep the original vector arithmetic for non-finite in-plane coordinates.
						useAxes = HasFiniteSliceAxis(columns, slice_w) && HasFiniteSliceAxis(rows, slice_h);
					}
				}

				// Match v + (v - v) * ratio even for -0. A single layer keeps the original sign.
				float inPlaneZero = slice_d == 1 ? -0f : 0f * ratio;
				for (int j = 0; j < slice_h; j++)
				{
					float row = useAxes ? rows[j] + inPlaneZero : 0f;
					int rowOffset = baseOffset + j * rowStride;
					for (int i = 0; i < slice_w; i++)
					{
						int idx0 = rowOffset + i * columnStride;
						int idx1 = idx0 + layerStride;

						float v0 = values != null ? values[idx0] : element.GetValue(idx0);
						float ansf = 0;

						if (slice_d == 1)
						{
							ansf = v0;
						}
						else
						{
							float v1 = values != null ? values[idx1] : element.GetValue(idx1);
							bool is_undef = false;

							if (element.useUndef)
							{
								if (v0 == element.undef || v1 == element.undef)
								{
									ansf     = element.undef;
									is_undef = true;
								}
							}

							if (!is_undef)
							{
								if (useFirst) ansf = v0;
								else if (useLast) ansf = v1;
								else ansf = v0 * inverseRatio + v1 * ratio;
							}
						}

						if (element.useUndef && ansf == element.undef)
						{
							texcolor[slice_w * j + i] = new Color(1f, 1f, 1f, 0);
						}
						else
						{
							var color = Mathf.Clamp((ansf - values_min) / values_diff, 0, 1f);
							texcolor[slice_w * j + i] = GetColor(color);
						}

						if (useAxes)
						{
							float column = columns[i] + inPlaneZero;
							vertices.Add(sliceX ? new Vector3(cut, column, row) :
								sliceY ? new Vector3(column, cut, row) : new Vector3(column, row, cut));
							continue;
						}

						int ix = sliceX ? idx : i;
						int iy = sliceX ? i : (sliceY ? idx : j);
						int iz = sliceZ ? idx : j;
						Vector3 pos = element.GetCoord(ix, iy, iz);

						if (slice_d != 1)
						{
							Vector3 next = element.GetCoord(ix + stepX, iy + stepY, iz + stepZ);
							pos = pos + (next - pos) * ratio;
						}

						vertices.Add(pos);
					}
				}
			}

			using (SetPixelsMarker.Auto())
			{
				texture.SetPixels(texcolor, 0);
			}
			using (ApplyMarker.Auto())
			{
				texture.Apply();
			}

			if (filterMode == FILTER_MODE.POINT) texture.filterMode = FilterMode.Point;
			else if (filterMode == FILTER_MODE.BILINEAR) texture.filterMode = FilterMode.Bilinear;
			else texture.filterMode = FilterMode.Trilinear;

			if (rebuildTopology)
				BuildTopology(slice_w, slice_h);

			using (MeshMarker.Auto())
			{
				var meshFilter = GetComponent<MeshFilter>();
				if (meshFilter == null) throw new InvalidOperationException("Missing MeshFilter.");
				meshFilter.sharedMesh = CreatePlane(rebuildTopology);
				topologyWidth = slice_w;
				topologyHeight = slice_h;
			}

			AssignTextureToMaterial();
		}

		private void BuildTopology(int slice_w, int slice_h)
		{
			using (IndicesMarker.Auto())
			{
				tri_idx = 0;

				for (int j = 0; j < slice_h - 1; j++)
				{
					for (int i = 0; i < slice_w - 1; i++)
					{
						int v0 = slice_w * j + i;
						int v1 = slice_w * (j + 1) + i;
						int v2 = slice_w * j + (i + 1);
						int v3 = slice_w * (j + 1) + (i + 1);

						triangles.Add(v0);
						triangles.Add(v1);
						triangles.Add(v3);
						triangles.Add(v0);
						triangles.Add(v3);
						triangles.Add(v2);

						tri_idx += 2;
					}
				}
			}

			using (UVMarker.Auto())
			{
				float du = 1f / (float)(slice_w - 1);
				float dv = 1f / (float)(slice_h - 1);

				for (int j = 0; j < slice_h; j++)
				{
					float v = dv * (float)j;
					for (int i = 0; i < slice_w; i++) texture_uv.Add(new Vector2(du * (float)i, v));
				}
			}
		}

		Mesh CreatePlane(bool rebuildTopology)
		{
			if (sliceMesh == null) sliceMesh = new Mesh();
			else if (rebuildTopology) sliceMesh.Clear();
			var mesh = sliceMesh;

			if (rebuildTopology) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
			mesh.SetVertices(vertices);
			if (rebuildTopology)
			{
				mesh.SetUVs(0, texture_uv);
				mesh.SetTriangles(triangles, 0);
			}
			using (NormalsMarker.Auto())
			{
				mesh.RecalculateNormals();
			}
			using (BoundsMarker.Auto())
			{
				mesh.RecalculateBounds();
			}

			return mesh;
		}
	}
}