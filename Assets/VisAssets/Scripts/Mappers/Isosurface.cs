//
// The part of Marching Cubes in this code was ported from VFIVE (isosurf.cpp).
// https://www.jamstec.go.jp/ceist/aeird/avcrg/vfive.ja.html
// The original code was written by Akira Kageyama (Kobe University) and Nobuaki Ohno (University of Hyogo).
//
// An implementation of graphics buffers was referenced from the code written by Keijiro Takahashi (Unity Technologies Japan).
// https://github.com/keijiro/ComputeMarchingCubes
//
using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace VisAssets.SciVis.Structured.Isosurface
{
	using ModuleState = Activation.ModuleState;

	// =========================================================================
	// Editor Extension
	// =========================================================================
#if UNITY_EDITOR
	[CustomEditor(typeof(Isosurface))]
	public class IsosurfaceEditor : Editor
	{
		SerializedProperty slider, threshold, min, max, shadingMode, useGPU, vramOptimization, triCount, shader;
		SerializedProperty builtinMaterial, urpMaterial;
		SerializedProperty castShadows, receiveShadows;

		private void OnEnable()
		{
			slider      = serializedObject.FindProperty("slider");
			threshold   = serializedObject.FindProperty("threshold");
			min         = serializedObject.FindProperty("min");
			max         = serializedObject.FindProperty("max");
			shadingMode = serializedObject.FindProperty("shadingMode");
			triCount    = serializedObject.FindProperty("triCount");
			useGPU      = serializedObject.FindProperty("useGPU");
			vramOptimization = serializedObject.FindProperty("vramOptimization");
			shader      = serializedObject.FindProperty("shader");
			builtinMaterial = serializedObject.FindProperty("builtinMaterial");
			urpMaterial     = serializedObject.FindProperty("urpMaterial");
			castShadows     = serializedObject.FindProperty("castShadows");
			receiveShadows  = serializedObject.FindProperty("receiveShadows");
		}

		public override bool RequiresConstantRepaint()
		{
			return EditorApplication.isPlaying && target is Isosurface surface && surface.useGPU;
		}

		public override void OnInspectorGUI()
		{
			var isosurface = target as Isosurface;

			serializedObject.Update();

			EditorGUI.BeginChangeCheck();

			GUILayout.Space(10f);

			float _threshold;
			if (EditorApplication.isPlaying && max.floatValue > min.floatValue)
			{
				_threshold = EditorGUILayout.Slider("Threshold: ", threshold.floatValue, min.floatValue, max.floatValue);
			}
			else
			{
				_threshold = EditorGUILayout.FloatField("Threshold: ", threshold.floatValue);
			}

			GUILayout.Space(5f);

			if (EditorApplication.isPlaying && useGPU.boolValue)
			{
				var state = isosurface.GpuCalculationState;
				EditorGUILayout.LabelField("GPU Result", state == Isosurface.GpuResult.CapacityExceeded ? "Capacity Exceeded" : state.ToString());
				EditorGUILayout.LabelField("Requested Threshold", _threshold.ToString("G9"));
				EditorGUILayout.LabelField("Displayed Threshold", isosurface.DisplayedGpuThreshold?.ToString("G9") ?? "No surface");
				EditorGUILayout.LabelField("Generated Triangles", isosurface.HasGeneratedGpuTriangleCount
					? isosurface.GeneratedGpuTriangleCount.ToString() : "—");
				EditorGUILayout.LabelField("Drawable Triangles", isosurface.DrawableGpuTriangleCount.ToString());
				EditorGUILayout.LabelField("GPU Triangle Capacity", isosurface.GpuTriangleCapacity.ToString());
				if (state == Isosurface.GpuResult.CapacityExceeded)
				{
					var message = isosurface.DisplayedGpuThreshold.HasValue
						? "The requested threshold exceeds GPU triangle capacity. Showing the previous result."
						: "GPU triangle capacity exceeded. No surface is displayed.";
					EditorGUILayout.HelpBox(isosurface.GpuFailureReason ?? message, MessageType.Warning);
				}
				else if (state == Isosurface.GpuResult.Failed)
					EditorGUILayout.HelpBox(isosurface.GpuFailureReason, MessageType.Error);
			}
			else
			{
				EditorGUILayout.LabelField("Triangles : " + (triCount.intValue).ToString());
			}

			GUILayout.Space(5f);

			EditorGUI.BeginDisabledGroup(EditorApplication.isPlaying);

			useGPU.boolValue = EditorGUILayout.ToggleLeft("Enable GPU Acceleration", useGPU.boolValue);

			GUILayout.Space(5f);

			EditorGUI.BeginDisabledGroup(!useGPU.boolValue);
			EditorGUI.indentLevel++;
			vramOptimization.boolValue = EditorGUILayout.ToggleLeft("Enable VRAM Optimization (4-float mode)", vramOptimization.boolValue);
			EditorGUI.indentLevel--;
			EditorGUI.EndDisabledGroup();

			EditorGUI.EndDisabledGroup();

			GUILayout.Space(5f);

			castShadows.boolValue = EditorGUILayout.ToggleLeft("Cast Shadows", castShadows.boolValue);

			GUILayout.Space(5f);

			receiveShadows.boolValue = EditorGUILayout.ToggleLeft("Receive Shadows", receiveShadows.boolValue);

			GUILayout.Space(10f);

			EditorGUILayout.PropertyField(builtinMaterial, new GUIContent("Built-in Material"));

			GUILayout.Space(5f);

			EditorGUILayout.PropertyField(urpMaterial, new GUIContent("URP Material"));

			GUILayout.Space(5f);

			EditorGUILayout.PropertyField(shader, new GUIContent("Compute Shader"));

			GUILayout.Space(5f);

			EditorGUILayout.PropertyField(serializedObject.FindProperty("UIPrefab"), new GUIContent("UI Prefab"));

			GUILayout.Space(5f);

/*
			if (EditorGUI.EndChangeCheck())
			{
				Undo.RecordObject(target, "Isosurface");
				if (isosurface != null)
				{
					var prop = serializedObject.FindProperty("isThresholdInitialized");
					if (prop != null) prop.boolValue = true;

					if (_threshold != threshold.floatValue) isosurface.SetValue(_threshold);
					isosurface.UpdateMaterialShader();
				}
				EditorUtility.SetDirty(target);
			}
*/
			if (EditorGUI.EndChangeCheck())
			{
				Undo.RecordObject(target, "Isosurface");

				if (isosurface != null)
				{
					var prop = serializedObject.FindProperty("isThresholdInitialized");
					if (prop != null) prop.boolValue = true;

					if (_threshold != threshold.floatValue)
					{
						threshold.floatValue = _threshold;

						var sliderProp = serializedObject.FindProperty("slider");
						if (sliderProp != null && max.floatValue > min.floatValue)
						{
							sliderProp.floatValue = (_threshold - min.floatValue) / (max.floatValue - min.floatValue);
						}

						if (Application.isPlaying)
						{
							isosurface.SetValue(_threshold);
						}
					}

					isosurface.UpdateMaterialShader();
				}

				EditorUtility.SetDirty(target);
			}

			serializedObject.ApplyModifiedProperties();
		}
	}
#endif

	// =========================================================================
	// Main Class
	// =========================================================================
	public class Isosurface : MapperModuleTemplate
	{
		public enum SHADING_MODE
		{
			FLAT,
			SMOOTH
		};
/*
		[StructLayout(LayoutKind.Sequential)]
		public struct VertexData
		{
			public Vector3 pos;
			public Vector3 norm;
			public Vector4 col;
		}
*/
		DataElement element;
		int []  dims;
		float[] values;

		[Range(0f, 1f)]
		public float slider;
		[SerializeField, ReadOnly]
		public float threshold;
		[SerializeField, ReadOnly]
		public float min;
		[SerializeField, ReadOnly]
		public float max = 1f;
		[SerializeField] public Color color;
		[SerializeField] public SHADING_MODE shadingMode;
		[SerializeField] public int triCount;

		[SerializeField] private Material builtinMaterial;
		[SerializeField] private Material urpMaterial;

		int cell_i, cell_j, cell_k;

		Mesh mesh;
		List<Vector3> vertices;
		List<Vector3> normals;
		List<Color>   colors;
		int[] indices;

		public ComputeShader shader = null;
		ComputeBuffer  tablesBuffer;

		ComputeBuffer  cvmBuffer;
		ComputeBuffer  cvBufferSingle;

		ComputeBuffer  dummyFloatBuffer;
		ComputeBuffer  dummyFloat4Buffer;

		ComputeBuffer  counterBuffer;
		ComputeBuffer  counterCheckBuffer;

#if UNITY_ANDROID && !UNITY_EDITOR
		private static readonly bool UseSeparateGpuMeshes = false;
		private const int InitialGpuTriangleCapacity = 65536 * 5;
#elif UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
		private static readonly bool UseSeparateGpuMeshes = true;
		private const int InitialGpuTriangleCapacity = 65536 * 21;
#elif UNITY_ANDROID
		private static readonly bool UseSeparateGpuMeshes = false;
		private const int InitialGpuTriangleCapacity = 65536 * 5;
#else
		private static readonly bool UseSeparateGpuMeshes = false;
		private const int InitialGpuTriangleCapacity = 65536 * 21;
#endif
		private const int MaxWindowsGpuTriangleCapacity = 4 * 1024 * 1024;
		private const long BytesPerMiB = 1024L * 1024L;
		private const long MaxWindowsGpuBudget = 2048 * BytesPerMiB;
		private const int GpuVertexStride = sizeof(float) * 10;
		private const int GpuIndexStride = sizeof(uint);

		private sealed class GpuOutput
		{
			internal readonly Mesh Mesh;
			internal readonly GraphicsBuffer VertexBuffer;
			internal readonly int TriangleCapacity;
			internal GraphicsFence? LastUse;
			internal long LastDispatch;
			internal DataElement Source;
			internal int SourceVersion;

			internal GpuOutput(Mesh mesh, GraphicsBuffer vertexBuffer, int triangleCapacity)
			{
				Mesh = mesh;
				VertexBuffer = vertexBuffer;
				TriangleCapacity = triangleCapacity;
			}

			internal void Dispose()
			{
				VertexBuffer.Dispose();
				Destroy(Mesh);
			}
		}

		// The two slots own the allocations. displayedGpuOutput may reference the spare slot.
		private GpuOutput gpuOutput;
		private GpuOutput spareGpuOutput;
		private GpuOutput displayedGpuOutput;
		private GpuOutput replacedGpuOutput;
		private GpuOutput retiredGpuOutput;
		private AsyncGPUReadbackRequest? retiredGpuReadback;
		private long gpuDispatchSerial;
		private long completedGpuDispatchSerial;
		private long deferredGpuOutputBytes;
		private int deferredGpuOutputFrame;
		private int gpuSourceVersion;
		internal enum GpuResult { Idle, Computing, Expanding, Completed, Empty, CapacityExceeded, Failed }
		internal GpuResult GpuCalculationState { get; private set; }
		internal float? DisplayedGpuThreshold { get; private set; }
		internal string GpuFailureReason { get; private set; }
		internal int GpuTriangleCapacity => (gpuOutput ?? spareGpuOutput)?.TriangleCapacity ?? 0;
		internal uint GeneratedGpuTriangleCount { get; private set; }
		internal bool HasGeneratedGpuTriangleCount { get; private set; }
		internal int DrawableGpuTriangleCount { get; private set; }

		int[]   packedTables;
		int     currentVolumeSize = -1;
		private bool isCalculating = false;
		private bool needsRecalculation = false;
		private bool gpuInputDirty;
		private int gpuRequestVersion;
		private AsyncGPUReadbackRequest? pendingGpuReadback;
		private string gpuInitializationError;

		[SerializeField, HideInInspector]
		private bool isThresholdInitialized = false;

		[SerializeField] public bool useGPU;
		[SerializeField] public bool vramOptimization = true;
		[SerializeField] private bool castShadows = false;
		[SerializeField] private bool receiveShadows = false;

#if UNITY_EDITOR
		protected override void Reset()
		{
			base.Reset();
		}
#endif

		public override void InitModule()
		{
			if (tablesBuffer != null) return;

			try
			{
				InitializeBuffers();
			}
			catch (Exception ex) when (useGPU)
			{
				gpuInitializationError = ex.Message;
				FailGpuResult(gpuInitializationError);
			}

			UpdateMaterialShader();
		}

		private void InitializeBuffers()
		{
			dims     = new int[3];
			if (useGPU) gpuOutput = CreateGpuOutputMesh(InitialGpuTriangleCapacity);
			else mesh = new Mesh();
			triCount = 0;

			if (dummyFloatBuffer == null)
			{
				dummyFloatBuffer = new ComputeBuffer(1, sizeof(float));
			}

			if (dummyFloat4Buffer == null)
			{
				dummyFloat4Buffer = new ComputeBuffer(1, sizeof(float) * 4);
			}

			var isosurfaceTables = new IsosurfaceV5Tables();
			packedTables = isosurfaceTables.PackingTables();

			if (!useGPU)
			{
				vertices = new List<Vector3>();
				normals  = new List<Vector3>();
				colors   = new List<Color>();
				mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
			}
			else
			{
				tablesBuffer  = new ComputeBuffer(packedTables.Length, sizeof(int));
				counterBuffer = new ComputeBuffer(1, sizeof(uint), ComputeBufferType.Counter);
				counterCheckBuffer = new ComputeBuffer(1, sizeof(uint), ComputeBufferType.IndirectArguments);
				counterBuffer.SetCounterValue(0);
			}
		}

		private static int ValidateGpuOutputCapacity(long triangleCapacity, long maxGraphicsBufferSize)
		{
			int maxCapacity = UseSeparateGpuMeshes ? MaxWindowsGpuTriangleCapacity : InitialGpuTriangleCapacity;
			if (triangleCapacity <= 0 || triangleCapacity > maxCapacity)
				throw new ArgumentOutOfRangeException(nameof(triangleCapacity), "GPU triangle capacity is outside the platform limit.");

			long vertexCount = checked(triangleCapacity * 3L);
			long indexCount = vertexCount;
			long vertexBytes = checked(vertexCount * GpuVertexStride);
			long indexBytes = checked(indexCount * GpuIndexStride);

			if (vertexCount > int.MaxValue || indexCount > int.MaxValue || vertexBytes > (long)uint.MaxValue + 1)
				throw new OverflowException("GPU mesh capacity exceeds the mesh index count or shader byte address range.");

			// This device limit applies to each buffer independently.
			if (vertexBytes > maxGraphicsBufferSize || indexBytes > maxGraphicsBufferSize)
				throw new InvalidOperationException("GPU mesh capacity exceeds the device limit for a single graphics buffer.");

			return (int)vertexCount;
		}

		private static long GetGpuOutputBytes(long capacity)
		{
			return checked(capacity * 3L * (GpuVertexStride + GpuIndexStride));
		}

		private static long GetGpuBufferBytes(ComputeBuffer buffer)
		{
			return buffer == null ? 0 : checked((long)buffer.count * buffer.stride);
		}

		private long GetLiveGpuBytes()
		{
			return checked(GetGpuBufferBytes(cvBufferSingle) + GetGpuBufferBytes(cvmBuffer) +
			               GetGpuBufferBytes(dummyFloatBuffer) + GetGpuBufferBytes(dummyFloat4Buffer) +
			               GetGpuBufferBytes(tablesBuffer) + GetGpuBufferBytes(counterBuffer) + GetGpuBufferBytes(counterCheckBuffer) +
			               GetGpuOutputBytes(gpuOutput?.TriangleCapacity ?? 0) +
			               GetGpuOutputBytes(spareGpuOutput?.TriangleCapacity ?? 0) +
			               GetGpuOutputBytes(replacedGpuOutput?.TriangleCapacity ?? 0) +
			               GetGpuOutputBytes(retiredGpuOutput?.TriangleCapacity ?? 0) +
			               (deferredGpuOutputFrame == Time.frameCount ? deferredGpuOutputBytes : 0));
		}

		private bool TryGetExpandedGpuCapacity(uint required, out int capacity, out string reason)
		{
			capacity = 0;
			reason = null;
			if (required > MaxWindowsGpuTriangleCapacity)
			{
				reason = $"Required triangles ({required:N0}) exceed the Windows limit ({MaxWindowsGpuTriangleCapacity:N0}).";
				return false;
			}
			if (SystemInfo.graphicsMemorySize <= 0)
			{
				reason = "GPU memory capacity is unknown. The output mesh was not expanded.";
				return false;
			}

			long maxBufferBytes = SystemInfo.maxGraphicsBufferSize;
			long deviceCapacity = Math.Min(maxBufferBytes / (3L * GpuVertexStride), maxBufferBytes / (3L * GpuIndexStride));
			if (required > deviceCapacity)
			{
				reason = "The required mesh exceeds the device limit for a single graphics buffer.";
				return false;
			}

			// Budget only the buffers this module owns. Leave headroom for rendering and other allocations.
			long budget = Math.Min(MaxWindowsGpuBudget, checked((long)SystemInfo.graphicsMemorySize * BytesPerMiB / 2));
			long liveBytes = GetLiveGpuBytes();
			long requiredPeak = checked(liveBytes + GetGpuOutputBytes(required));
			if (requiredPeak > budget)
			{
				reason = $"Estimated GPU buffer peak ({requiredPeak / (double)BytesPerMiB:F1} MiB) exceeds the Isosurface budget ({budget / (double)BytesPerMiB:F1} MiB).";
				return false;
			}

			const int capacityIncrement = 65536;
			long roundedCapacity = checked(((long)required + capacityIncrement - 1) / capacityIncrement * capacityIncrement);
			roundedCapacity = Math.Min(roundedCapacity, Math.Min(deviceCapacity, MaxWindowsGpuTriangleCapacity));
			long roundedPeak = checked(liveBytes + GetGpuOutputBytes(roundedCapacity));
			capacity = checked((int)(roundedPeak <= budget ? roundedCapacity : required));
			return true;
		}

		private static GpuOutput CreateGpuOutputMesh(int triangleCapacity)
		{
			int vertexCount = ValidateGpuOutputCapacity(triangleCapacity, SystemInfo.maxGraphicsBufferSize);
			var outputMesh = new Mesh();

			GraphicsBuffer outputVertexBuffer = null;
			try
			{
				outputMesh.vertexBufferTarget |= GraphicsBuffer.Target.Raw;
				var vp = new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3);
				var vn = new VertexAttributeDescriptor(VertexAttribute.Normal,   VertexAttributeFormat.Float32, 3);
				var vc = new VertexAttributeDescriptor(VertexAttribute.Color,    VertexAttributeFormat.Float32, 4);

				outputMesh.SetVertexBufferParams(vertexCount, vp, vn, vc);
				outputMesh.SetIndexBufferParams(vertexCount, IndexFormat.UInt32);
				outputMesh.subMeshCount = 1;
				var outputIndices = new int[vertexCount];

				for (int i = 0; i < outputIndices.Length; i++)
				{
					outputIndices[i] = i;
				}

				outputMesh.SetIndices(outputIndices, MeshTopology.Triangles, 0);
				outputMesh.SetSubMesh(0, new SubMeshDescriptor(0, 0, MeshTopology.Triangles), MeshUpdateFlags.DontRecalculateBounds);
				outputVertexBuffer = outputMesh.GetVertexBuffer(0);
				if (outputVertexBuffer == null || !outputVertexBuffer.IsValid())
					throw new InvalidOperationException("Could not acquire the GPU mesh vertex buffer.");

				return new GpuOutput(outputMesh, outputVertexBuffer, triangleCapacity);
			}
			catch
			{
				outputVertexBuffer?.Dispose();
				Destroy(outputMesh);
				throw;
			}
		}

		public override int BodyFunc()
		{
			if (pdf.dataLoaded)
			{
				Draw();
			}

			return 1;
		}

		public override void SetParameters()
		{
			// The parent update in the same Mapper update will start the GPU calculation.
			if (useGPU && activation != null && IsParentChange(activation.GetParentChanged())) return;
			if (pdf.dataLoaded)
			{
				Calc();
			}
		}

		public override void ReSetParameters()
		{
			if (!pdf.dataLoaded) return;

			if (useGPU && UseSeparateGpuMeshes)
			{
				++gpuSourceVersion;
				ClearGpuDisplay();
				if (pdf.elements == null || pdf.elements.Length == 0 || pdf.elements[0] == null || !pdf.elements[0].isActive)
				{
					InvalidateGpuSource();
					return;
				}
			}

			if (useGPU) gpuInputDirty = true;

			element = pdf.elements[0];
			dims = element.dims;
			values = element.values;

			InitLevel();
			UpdateMaterialShader();
			Calc();
		}

		private bool HasGpuSource(DataElement source)
		{
			return source != null && pdf != null && pdf.dataLoaded && pdf.elements != null &&
			       pdf.elements.Length > 0 && ReferenceEquals(pdf.elements[0], source) && source.isActive;
		}

		private void LateUpdate()
		{
			// MapperModuleTemplate skips its update when the parent has no loaded data.
			if (!UseSeparateGpuMeshes || !useGPU) return;
			ReleaseRetiredGpuOutput();
			if (element == null) return;
			if (!HasGpuSource(element))
			{
				InvalidateGpuSource();
			}
			else if (displayedGpuOutput != null &&
			         (displayedGpuOutput.SourceVersion != gpuSourceVersion ||
			          !ReferenceEquals(displayedGpuOutput.Source, element) ||
			          (activation != null && IsParentChange(activation.GetParentChanged()))))
			{
				ClearGpuDisplay();
				ResetGpuResult(GpuResult.Idle);
			}
		}

		private void InvalidateGpuSource()
		{
			++gpuRequestVersion;
			needsRecalculation = false;
			element = null;
			ClearGpuDisplay();
			ResetGpuResult(GpuResult.Idle);
		}

		private void OnEnable()
		{
			if (useGPU && element != null && activation != null)
				activation.SetParameterChanged(ModuleState.PARAMETER_CHANGED);
		}

		private void OnDisable()
		{
			if (!useGPU) return;
			++gpuRequestVersion;
			StopAllCoroutines();
			isCalculating = false;
			needsRecalculation = false;
			FinishGpuExpansion(false);
			ClearGpuDisplay();
			ResetGpuResult(GpuResult.Idle);
		}

		private void OnDestroy()
		{
			StopAllCoroutines();

			if (TryGetComponent<MeshFilter>(out var filter))
			{
				filter.sharedMesh = null;
			}

			if (TryGetComponent<MeshRenderer>(out var renderer))
			{
				renderer.sharedMaterial = null;
			}

			// Stopping the coroutine does not cancel an already issued GPU readback.
			if (pendingGpuReadback is AsyncGPUReadbackRequest request && !request.done)
				request.WaitForCompletion();
			DisposeBuffers();
		}

		public void UpdateMaterialShader()
		{
			var pipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline ?? UnityEngine.QualitySettings.renderPipeline;
			bool isURP = pipeline != null;

			Material targetMaterial = isURP ? urpMaterial : builtinMaterial;

			if (TryGetComponent<MeshRenderer>(out var renderer))
			{
				renderer.sharedMaterial = targetMaterial;

				renderer.shadowCastingMode = castShadows
					? UnityEngine.Rendering.ShadowCastingMode.On
					: UnityEngine.Rendering.ShadowCastingMode.Off;
					
				renderer.receiveShadows = receiveShadows;
			}
		}

		private void DisposeBuffers()
		{
			if (tablesBuffer != null) tablesBuffer.Dispose();
			if (counterBuffer != null) counterBuffer.Dispose();
			if (counterCheckBuffer != null) counterCheckBuffer.Dispose();
			gpuOutput?.Dispose();
			spareGpuOutput?.Dispose();
			replacedGpuOutput?.Dispose();
			retiredGpuOutput?.Dispose();
			if (cvmBuffer != null) cvmBuffer.Dispose();
			if (cvBufferSingle != null) cvBufferSingle.Dispose();
			if (dummyFloatBuffer != null) dummyFloatBuffer.Dispose();
			if (dummyFloat4Buffer != null) dummyFloat4Buffer.Dispose();
		}

		private void PrepareDataBuffer()
		{
			if (!useGPU) return;

			if (dims[0] <= 0 || dims[1] <= 0 || dims[2] <= 0) return;

			int volumeSize = checked(dims[0] * dims[1] * dims[2]);
			if (values == null || values.Length < volumeSize)
				throw new InvalidOperationException("Isosurface values do not cover the input grid.");

			if (vramOptimization)
			{
				shader.EnableKeyword("VRAM_OPTIMIZATION_ON");

				if (cvBufferSingle == null || currentVolumeSize != volumeSize)
				{
					if (cvBufferSingle != null)
					{
						cvBufferSingle.Dispose();
					}

					cvBufferSingle = new ComputeBuffer(volumeSize, sizeof(float) * 4);
					currentVolumeSize = volumeSize;
				}

				Vector4[] cv = new Vector4[volumeSize];

				Parallel.For(0, volumeSize, i => {
					Vector3 position = GetCoordVec(i);
					cv[i] = new Vector4(position.x, position.y, position.z, values[i]);
				});

				cvBufferSingle.SetData(cv);
			}
			else
			{
				int packedLength = checked(volumeSize * 13);
				shader.DisableKeyword("VRAM_OPTIMIZATION_ON");

				if (cvmBuffer == null || currentVolumeSize != volumeSize)
				{
					if (cvmBuffer != null)
					{
						cvmBuffer.Dispose();
					}

					cvmBuffer = new ComputeBuffer(packedLength, sizeof(float));
					currentVolumeSize = volumeSize;
				}

				float[] cvmData = new float[packedLength];

				Parallel.For(0, volumeSize, i => {
					Vector3 position = GetCoordVec(i);
					cvmData[i * 13 + 0] = position.x;
					cvmData[i * 13 + 1] = position.y;
					cvmData[i * 13 + 2] = position.z;
					cvmData[i * 13 + 3] = values[i];
					for (int n = 4; n < 13; n++) cvmData[i * 13 + n] = 0;
				});

				cvmBuffer.SetData(cvmData);

				int kernel = shader.FindKernel("GenCoordPrep");
				shader.SetInts("dims", dims);

				shader.SetBuffer(kernel, "cvm", cvmBuffer);
				shader.SetBuffer(kernel, "cvBuffer", dummyFloat4Buffer);

				uint sx, sy, sz;
				shader.GetKernelThreadGroupSizes(kernel, out sx, out sy, out sz);
				shader.Dispatch(kernel, (dims[0] + (int)sx - 1) / (int)sx, (dims[1] + (int)sy - 1) / (int)sy, (dims[2] + (int)sz - 1) / (int)sz);
			}
		}

		private void ValidateGpuCounterRange()
		{
			// IsosurfaceV5Tables emits at most four triangles for each valid cell.
			long cells = checked(Math.Max(0L, dims[0] - 1L) * Math.Max(0L, dims[1] - 1L) * Math.Max(0L, dims[2] - 1L));
			if (checked(cells * 4L) > uint.MaxValue)
				throw new InvalidOperationException("The grid can overflow the GPU triangle counter.");
		}

		private void FinishGpuExpansion(bool published)
		{
			if (replacedGpuOutput == null) return;
			retiredGpuOutput = published ? replacedGpuOutput : gpuOutput;
			retiredGpuReadback = published ? null : pendingGpuReadback;
			if (!published) gpuOutput = replacedGpuOutput;
			replacedGpuOutput = null;
			ReleaseRetiredGpuOutput();
		}

		private void ReleaseRetiredGpuOutput()
		{
			if (retiredGpuOutput == null ||
			    (retiredGpuReadback is AsyncGPUReadbackRequest request && !request.done) ||
			    (retiredGpuOutput.LastUse is GraphicsFence fence
				    ? !fence.passed
				    : retiredGpuOutput.LastDispatch > completedGpuDispatchSerial)) return;

			// Destroy is deferred by Unity. Keep these bytes in the budget through this frame.
			if (deferredGpuOutputFrame != Time.frameCount)
			{
				deferredGpuOutputFrame = Time.frameCount;
				deferredGpuOutputBytes = 0;
			}
			deferredGpuOutputBytes = checked(deferredGpuOutputBytes + GetGpuOutputBytes(retiredGpuOutput.TriangleCapacity));
			retiredGpuOutput.Dispose();
			retiredGpuOutput = null;
			retiredGpuReadback = null;
		}

		public void Calc()
		{
			if (element == null) return;
			if (!useGPU)
			{
				RunCPUCalc();
				return;
			}

			if (!isActiveAndEnabled) return;
			if (UseSeparateGpuMeshes && !HasGpuSource(element)) return;
			++gpuRequestVersion;
			ResetGpuResult(GpuResult.Computing);
			needsRecalculation = true;
			if (isCalculating) return;
			isCalculating = true;
			StartCoroutine(CalcRoutine());
		}

		private IEnumerator CalcRoutine()
		{
			// On re-enable, wait for GPU work abandoned by the previous coroutine.
			if (pendingGpuReadback is AsyncGPUReadbackRequest previous)
			{
				if (!previous.done) yield return new WaitUntil(() => previous.done);
				if (!previous.hasError) completedGpuDispatchSerial = gpuDispatchSerial;
			}
			pendingGpuReadback = null;

			while (needsRecalculation)
			{
				// This slot may have been used for drawing before the most recent swap.
				if (gpuOutput?.LastUse is GraphicsFence lastUse && !lastUse.passed)
					yield return new WaitUntil(() => lastUse.passed);
				if (!needsRecalculation) break;

				needsRecalculation = false;
				int version = gpuRequestVersion;
				float requestedThreshold = threshold;
				var sourceElement = element;
				int sourceVersion = gpuSourceVersion;
				uint? requiredTriangles = null;
				bool reuseExpandedOutput = false;
				try
				{
					if (gpuInitializationError != null)
						throw new InvalidOperationException(gpuInitializationError);
					if (shader == null || tablesBuffer == null)
						throw new InvalidOperationException("GPU isosurface resources are unavailable.");
					if (UseSeparateGpuMeshes)
					{
						if (!HasGpuSource(sourceElement))
						{
							InvalidateGpuSource();
							break;
						}
						ValidateGpuCounterRange();
						if (gpuOutput == null) gpuOutput = CreateGpuOutputMesh(InitialGpuTriangleCapacity);
					}
					if (gpuInputDirty)
					{
						PrepareDataBuffer();
						gpuInputDirty = false;
					}
				}
				catch (Exception ex)
				{
					FailGpuResult(ex.Message);
					break;
				}

				// A second dispatch is available only to the same request, after a successful expansion.
				for (int attempt = 0; attempt < 2; attempt++)
				{
					AsyncGPUReadbackRequest request;
					try
					{
						if (UseSeparateGpuMeshes)
						{
							if (ReferenceEquals(gpuOutput, displayedGpuOutput))
								throw new InvalidOperationException("The displayed isosurface mesh cannot be used for GPU output.");
							SetGpuIndexCount(gpuOutput, 0);
						}
						request = DispatchGpuCalculation(requestedThreshold);
						pendingGpuReadback = request;
					}
					catch (Exception ex)
					{
						FailGpuResult(ex.Message);
						break;
					}

					yield return new WaitUntil(() => request.done);
					pendingGpuReadback = null;
					if (!request.hasError) completedGpuDispatchSerial = gpuDispatchSerial;
					if (!IsGpuRequestCurrent(version, requestedThreshold, sourceElement, sourceVersion))
					{
						// With a newer threshold queued for this input, reuse the allocation without publishing its contents.
						reuseExpandedOutput = needsRecalculation && sourceVersion == gpuSourceVersion && HasGpuSource(sourceElement);
						if (version == gpuRequestVersion) ResetGpuResult(GpuResult.Idle);
						break;
					}

					try
					{
						if (request.hasError) throw new InvalidOperationException("GPU triangle counter readback failed.");
						uint count = request.GetData<uint>()[0];
						SetGeneratedGpuTriangleCount(count);
						if (requiredTriangles.HasValue && count != requiredTriangles.Value)
							throw new InvalidOperationException($"GPU regeneration produced {count:N0} triangles; expected {requiredTriangles.Value:N0}.");

						if (!UseSeparateGpuMeshes || count <= (uint)gpuOutput.TriangleCapacity)
						{
							ApplyGpuOutputCount(count, requestedThreshold, sourceElement, sourceVersion);
							FinishGpuExpansion(true);
							break;
						}

						requiredTriangles = count;
						GpuCalculationState = GpuResult.Expanding;
					}
					catch (Exception ex)
					{
						FailGpuResult(ex.Message);
						break;
					}

					// If a reused expansion also falls short, release it before considering another candidate.
					FinishGpuExpansion(false);
					// Let newer UI or parent requests supersede this count before allocating.
					yield return null;
					if (!IsGpuRequestCurrent(version, requestedThreshold, sourceElement, sourceVersion))
					{
						if (version == gpuRequestVersion) ResetGpuResult(GpuResult.Idle);
						break;
					}

					try
					{
						ReleaseRetiredGpuOutput();
						if (retiredGpuOutput != null)
						{
							GpuCalculationState = GpuResult.CapacityExceeded;
							GpuFailureReason = "The previous GPU output is still in use. Try the threshold again after it is released.";
							break;
						}
						if (!TryGetExpandedGpuCapacity(requiredTriangles.Value, out int capacity, out string reason))
						{
							GpuCalculationState = GpuResult.CapacityExceeded;
							GpuFailureReason = reason;
							break;
						}
						if (!IsGpuRequestCurrent(version, requestedThreshold, sourceElement, sourceVersion)) break;

						var expandedOutput = CreateGpuOutputMesh(capacity);
						replacedGpuOutput = gpuOutput;
						gpuOutput = expandedOutput;
						if (!IsGpuRequestCurrent(version, requestedThreshold, sourceElement, sourceVersion)) break;
					}
					catch (Exception ex)
					{
						FailGpuResult($"Could not expand the GPU output mesh: {ex.Message}");
						break;
					}
				}
				if (!reuseExpandedOutput) FinishGpuExpansion(false);
			}
			FinishGpuExpansion(false);
			isCalculating = false;
		}

		private bool IsGpuRequestCurrent(int version, float requestedThreshold, DataElement source, int sourceVersion)
		{
			return version == gpuRequestVersion && isActiveAndEnabled && requestedThreshold.Equals(threshold) &&
			       pdf != null && pdf.dataLoaded && pdf.elements != null && pdf.elements.Length > 0 &&
			       ReferenceEquals(pdf.elements[0], source) &&
			       (!UseSeparateGpuMeshes || (HasGpuSource(source) && sourceVersion == gpuSourceVersion)) &&
			       (activation == null || !IsParentChange(activation.GetParentChanged()));
		}

		private AsyncGPUReadbackRequest DispatchGpuCalculation(float requestedThreshold)
		{
			int kernel = shader.FindKernel("Calc");
			shader.SetFloat("threshold", requestedThreshold);
			shader.SetFloat("_min", element.min);
			shader.SetFloat("_max", element.max);
			shader.SetBool("useLegacyGPU", !vramOptimization);
			shader.SetInts("dims", dims);
			shader.SetInt("maximumVertexNum", gpuOutput.TriangleCapacity * 3);

			counterBuffer.SetCounterValue(0);
			shader.SetBuffer(kernel, "counter", counterBuffer);
			tablesBuffer.SetData(packedTables);
			shader.SetBuffer(kernel, "tables", tablesBuffer);
			shader.SetBuffer(kernel, "vertices", gpuOutput.VertexBuffer);

			if (vramOptimization)
			{
				shader.EnableKeyword("VRAM_OPTIMIZATION_ON");
				shader.SetBuffer(kernel, "cvBuffer", cvBufferSingle);
				shader.SetBuffer(kernel, "cvm", dummyFloatBuffer);
			}
			else
			{
				shader.DisableKeyword("VRAM_OPTIMIZATION_ON");
				shader.SetBuffer(kernel, "cvBuffer", dummyFloat4Buffer);
				shader.SetBuffer(kernel, "cvm", cvmBuffer);
			}

			uint sx, sy, sz;
			shader.GetKernelThreadGroupSizes(kernel, out sx, out sy, out sz);
			shader.Dispatch(kernel, (dims[0] + (int)sx - 1) / (int)sx, (dims[1] + (int)sy - 1) / (int)sy, (dims[2] + (int)sz - 1) / (int)sz);

			// Retain a completion marker even if CopyCount or Request fails to enqueue.
			if (UseSeparateGpuMeshes)
			{
				gpuOutput.LastDispatch = ++gpuDispatchSerial;
				gpuOutput.LastUse = null;
				MarkGpuOutputUse(gpuOutput);
			}
			ComputeBuffer.CopyCount(counterBuffer, counterCheckBuffer, 0);
			return AsyncGPUReadback.Request(counterCheckBuffer);
		}

		private void ResetGpuResult(GpuResult state)
		{
			if (!UseSeparateGpuMeshes)
			{
				if (DrawableGpuTriangleCount > 0 && gpuOutput != null) SetGpuIndexCount(gpuOutput, 0);
				DrawableGpuTriangleCount = 0;
				DisplayedGpuThreshold = null;
			}
			GeneratedGpuTriangleCount = 0;
			HasGeneratedGpuTriangleCount = false;
			triCount = 0;
			GpuFailureReason = null;
			GpuCalculationState = state;
		}

		private void FailGpuResult(string reason)
		{
			GpuCalculationState = GpuResult.Failed;
			GpuFailureReason = reason;
		}

		private void SetGeneratedGpuTriangleCount(uint generatedTriangleCount)
		{
			GeneratedGpuTriangleCount = generatedTriangleCount;
			HasGeneratedGpuTriangleCount = true;
			triCount = (int)Math.Min(generatedTriangleCount, (uint)int.MaxValue);
		}

		private void ApplyGpuOutputCount(uint generatedTriangleCount, float requestedThreshold, DataElement source, int sourceVersion)
		{
			if (generatedTriangleCount > (uint)gpuOutput.TriangleCapacity)
			{
				GpuCalculationState = GpuResult.CapacityExceeded;
				return;
			}
			if (generatedTriangleCount == 0)
			{
				ClearGpuDisplay();
				GpuCalculationState = GpuResult.Empty;
				return;
			}

			int drawableTriangleCount = (int)generatedTriangleCount;
			SetGpuIndexCount(gpuOutput, checked(drawableTriangleCount * 3));
			if (UseSeparateGpuMeshes)
			{
				gpuOutput.Mesh.bounds = GetGpuBounds(source);
				gpuOutput.Source = source;
				gpuOutput.SourceVersion = sourceVersion;
				if (displayedGpuOutput != null) MarkGpuOutputUse(displayedGpuOutput);
				GetComponent<MeshFilter>().sharedMesh = gpuOutput.Mesh;
				displayedGpuOutput = gpuOutput;
				gpuOutput = spareGpuOutput;
				spareGpuOutput = displayedGpuOutput;
				if (gpuOutput != null) gpuOutput.Source = null;
			}
			DrawableGpuTriangleCount = drawableTriangleCount;
			DisplayedGpuThreshold = requestedThreshold;
			GpuCalculationState = GpuResult.Completed;
		}

		private static void SetGpuIndexCount(GpuOutput output, int indexCount)
		{
			output.Mesh.SetSubMesh(0, new SubMeshDescriptor(0, indexCount, MeshTopology.Triangles), MeshUpdateFlags.DontRecalculateBounds);
		}

		private static void MarkGpuOutputUse(GpuOutput output)
		{
			// Dispatch and drawing use the graphics queue. Where supported, explicitly
			// wait for prior uses before repurposing an output slot.
			if (SystemInfo.supportsGraphicsFence)
				output.LastUse = Graphics.CreateGraphicsFence(GraphicsFenceType.CPUSynchronisation, SynchronisationStageFlags.PixelProcessing);
		}

		private void ClearGpuDisplay()
		{
			if (!UseSeparateGpuMeshes || displayedGpuOutput == null) return;
			MarkGpuOutputUse(displayedGpuOutput);
			GetComponent<MeshFilter>().sharedMesh = null;
			displayedGpuOutput.Source = null;
			displayedGpuOutput = null;
			DisplayedGpuThreshold = null;
			DrawableGpuTriangleCount = 0;
		}

		private int GetTriangleNum(int i) { return packedTables[i]; }
		private int GetEdgeEndVert(int j, int i) { return packedTables[256 + j * 2 + i]; }
		private int GetTriangle(int k, int j, int i) { return packedTables[256 + (12 * 2) + 3 * 4 * k + 3 * j + i]; }

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
		private int GetIndex(int i, int j, int k) { return (dims[1] * k + j) * dims[0] + i; }

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
		private float GetValue(int i, int j, int k) { return values[GetIndex(i, j, k)]; }

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
		private Vector3 GetCoordVec(int i, int j, int k)
		{
			return element.GetCoord(i, j, k);
		}

		private Vector3 GetCoordVec(int index)
		{
			// Decode the X-fastest index used by the values and GPU buffers.
			int row = index / dims[0];
			int k = row / dims[1];
			int j = row - k * dims[1];
			int i = index - row * dims[0];
			return GetCoordVec(i, j, k);
		}

		private void VertIntPosition(int vert, ref int i, ref int j, ref int k)
		{
			i = cell_i + (vert & 1);
			j = cell_j + ((vert >> 1) & 1);
			k = cell_k + ((vert >> 2) & 1);
		}

		private void RunCPUCalc()
		{
			vertices.Clear();
			normals.Clear();
			colors.Clear();
			triCount = 0;

			for (cell_k = 0; cell_k < dims[2] - 1; cell_k++)
			{
				for (cell_j = 0; cell_j < dims[1] - 1; cell_j++)
				{
					for (cell_i = 0; cell_i < dims[0] - 1; cell_i++)
					{
						UnitCube();
					}
				}
			}

			indices = new int[triCount * 3];

			for (int i = 0; i < triCount * 3; i++)
			{
				indices[i] = i;
			}

			Draw();
		}

		private Vector3 Grad(int i, int j, int k)
		{
			int iPrev = i == 0 ? 0 : i - 1;
			int iNext = i == dims[0] - 1 ? i : i + 1;
			int jPrev = j == 0 ? 0 : j - 1;
			int jNext = j == dims[1] - 1 ? j : j + 1;
			int kPrev = k == 0 ? 0 : k - 1;
			int kNext = k == dims[2] - 1 ? k : k + 1;

			float divI = (i == 0 || i == dims[0] - 1) ? 1f : 2f;
			float divJ = (j == 0 || j == dims[1] - 1) ? 1f : 2f;
			float divK = (k == 0 || k == dims[2] - 1) ? 1f : 2f;

			float dfd1 = (GetValue(iNext, j, k) - GetValue(iPrev, j, k)) / divI;
			float dfd2 = (GetValue(i, jNext, k) - GetValue(i, jPrev, k)) / divJ;
			float dfd3 = (GetValue(i, j, kNext) - GetValue(i, j, kPrev)) / divK;

			Vector3 vPrevX = GetCoordVec(iPrev, j, k); Vector3 vNextX = GetCoordVec(iNext, j, k);
			Vector3 vPrevY = GetCoordVec(i, jPrev, k); Vector3 vNextY = GetCoordVec(i, jNext, k);
			Vector3 vPrevZ = GetCoordVec(i, j, kPrev); Vector3 vNextZ = GetCoordVec(i, j, kNext);

			Vector3 dx = (vNextX - vPrevX) / divI;
			Vector3 dy = (vNextY - vPrevY) / divJ;
			Vector3 dz = (vNextZ - vPrevZ) / divK;

			float jac = dx.x * (dy.y * dz.z - dy.z * dz.y) - dy.x * (dx.y * dz.z - dx.z * dz.y) + dz.x * (dx.y * dy.z - dx.z * dy.y);

			if (jac == 0f) return Vector3.zero;

			float gx = ((dy.y * dz.z - dy.z * dz.y) * dfd1 + (dy.z * dx.z - dx.y * dz.z) * dfd2 + (dx.y * dy.z - dy.y * dx.z) * dfd3) / jac;
			float gy = ((dz.y * dy.x - dy.y * dz.x) * dfd1 + (dx.x * dz.z - dz.x * dx.z) * dfd2 + (dy.x * dx.z - dx.x * dy.z) * dfd3) / jac;
			float gz = ((dy.x * dz.y - dz.x * dy.y) * dfd1 + (dz.x * dx.y - dx.x * dz.y) * dfd2 + (dx.x * dy.y - dy.x * dx.y) * dfd3) / jac;

			Vector3 g = new Vector3(gx, gy, gz);
			float gg = g.magnitude;

			return gg > 0.0f ? -g / gg : Vector3.zero;
		}

		private void CrossPoint(int edge, out Vector3 vert, out Vector3 norm)
		{
			int i0 = 0, j0 = 0, k0 = 0, i1 = 0, j1 = 0, k1 = 0;
			VertIntPosition(GetEdgeEndVert(edge, 0), ref i0, ref j0, ref k0);
			VertIntPosition(GetEdgeEndVert(edge, 1), ref i1, ref j1, ref k1);

			float val0 = GetValue(i0, j0, k0);
			float val1 = GetValue(i1, j1, k1);

			float weight0 = (val1 != val0) ? (val1 - threshold) / (val1 - val0) : 0f;
			float weight1 = 1f - weight0;

			Vector3 p0 = GetCoordVec(i0, j0, k0);
			Vector3 p1 = GetCoordVec(i1, j1, k1);
			vert = p0 * weight0 + p1 * weight1;

			Vector3 n0 = Grad(i0, j0, k0);
			Vector3 n1 = Grad(i1, j1, k1);
			norm = n0 * weight0 + n1 * weight1;
		}

		private void AddTriangleGeom(Vector3 v0, Vector3 v1, Vector3 v2, Vector3 n0, Vector3 n1, Vector3 n2)
		{
			vertices.Add(v0);
			vertices.Add(v1);
			vertices.Add(v2);
			normals.Add(n0);
			normals.Add(n1);
			normals.Add(n2);

			Color c = GetColor();
			colors.Add(c);
			colors.Add(c);
			colors.Add(c);
		}

		private Color GetColor()
		{
			float level = (element.max - threshold) / (element.max - element.min);
			float r=0f, g=0f, b=0f, a=1f;

			if (level < 0.5f)
			{
				r = 0f;
			}
			else if (level >= 0.5f && level < 5f / 6f)
			{
				r = 6f * (level - 0.5f);
			}
			else if (level >= 5f / 6f)
			{
				r = 1f;
			}

			if (level < 1f / 3f)
			{
				g = 3f * level;
			}
			else if (level >= 1f / 3f && level < 2f / 3f)
			{
				g = 1f;
			}
			else if (level >= 2f / 3f)
			{
				g = 1f - 3f * (level - 2f / 3f);
			}

			if (level < 1f/3f)
			{
				b = 1f;
			}
			else if (level >= 1f / 3f && level < 1f / 2f)
			{
				b = 1f - 6f * (level - 1f / 3f);
			}
			else if (level >= 1f / 2f)
			{
				b = 0f;
			}

			return new Color(r, g, b, a);
		}

		private int CellCode(int i0, int j0, int k0)
		{
			int sum = 0, code = 0;

			for (int k = k0 + 1; k >= k0; k--)
			{
				for (int j = j0 + 1; j >= j0; j--)
				{
					for (int i = i0 + 1; i >= i0; i--)
					{
						int bit = (GetValue(i, j, k) > threshold ? 1 : 0);

						code |= bit;

						if (i != i0 || j != j0 || k != k0) code <<= 1;

						sum += bit;
					}
				}
			}

			if (sum > 4)
			{
				code = (byte)~code;
			}

			return code;
		}

		private void UnitCube()
		{
			int code = CellCode(cell_i, cell_j, cell_k);
			int p = GetTriangleNum(code);

			while (p-- > 0)
			{
				int edge0 = GetTriangle(code, p, 0);
				int edge1 = GetTriangle(code, p, 1);
				int edge2 = GetTriangle(code, p, 2);

				CrossPoint(edge0, out Vector3 p0, out Vector3 n0);
				CrossPoint(edge1, out Vector3 p1, out Vector3 n1);
				CrossPoint(edge2, out Vector3 p2, out Vector3 n2);

				AddTriangleGeom(p0, p1, p2, n0, n1, n2);
				triCount++;
			}
		}

		private void InitLevel()
		{
			min = element.min;
			max = element.max;

			if (!isThresholdInitialized)
			{
				threshold = element.average + element.variance * 3f;
				isThresholdInitialized = true;
			}

			threshold = Mathf.Clamp(threshold, min, max);
			slider = (max > min) ? (threshold - min) / (max - min) : 0f;
		}

		public override void ResetUI()
		{
			if (element == null) return;

			var sliderObj = UIPanel.transform.Find("Threshold/Slider");

			if (sliderObj != null)
			{
				var sliderComp = sliderObj.GetComponent<Slider>();
				if (sliderComp != null)
				{
					sliderComp.minValue = element.min;
					sliderComp.maxValue = element.max;
					sliderComp.value    = threshold;
				}
			}
		}

		public void SetValue(float value)
		{
			float previousThreshold = threshold;
			threshold = Mathf.Clamp(value, min, max);
			slider = (threshold - min) / (max - min);

			if (Application.isPlaying && activation != null)
			{
				if (useGPU && isActiveAndEnabled && element != null && !previousThreshold.Equals(threshold))
				{
					++gpuRequestVersion;
					ResetGpuResult(GpuResult.Computing);
					if (isCalculating) needsRecalculation = true;
				}
				activation.SetParameterChanged(ModuleState.PARAMETER_CHANGED);
			}
		}

		public void Draw()
		{
			var meshFilter = GetComponent<MeshFilter>();
			if (!useGPU)
			{
				mesh.Clear();
				mesh.SetVertices(vertices);
				mesh.SetNormals(normals);
				mesh.SetColors(colors);
				mesh.SetIndices(indices, MeshTopology.Triangles, 0);
				mesh.RecalculateBounds();
				meshFilter.mesh = mesh;
			}
			else if (!UseSeparateGpuMeshes)
			{
				if (gpuOutput == null || element == null) return;
				gpuOutput.Mesh.bounds = GetGpuBounds(element);
				meshFilter.sharedMesh = gpuOutput.Mesh;
			}
		}

		private UnityEngine.Bounds GetGpuBounds(DataElement source)
		{
			var scale = transform.localScale;
			var v0 = Vector3.Scale(source.boundMin, scale);
			var v1 = Vector3.Scale(source.boundMax, scale);
			return new UnityEngine.Bounds(v0 + (v1 - v0) / 2, (v1 - v0) * 2);
		}
	}
}
