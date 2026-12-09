using System;
using System.Buffers.Binary;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace VisAssets.SciVis.Structured.DataLoader
{
	using ModuleState = Activation.ModuleState;
	using FieldType   = DataElement.FieldType;

	// =========================================================================
	// Editor Extension
	// =========================================================================
#if UNITY_EDITOR
	[CustomEditor(typeof(ReadRAW))]
	public class ReadRAWEditor : ReadModuleTemplateEditor
	{
		SerializedProperty dims;
		SerializedProperty varname;

		/// <summary>
		/// Overrides the base class method. Initializes serialized properties.
		/// </summary>
		protected override void OnEnable()
		{
			base.OnEnable();

			dims = serializedObject.FindProperty("dims");
			varname = serializedObject.FindProperty("varname");
		}

		/// <summary>
		/// Overrides the base class method. Draws additional data format settings specific to this module.
		/// </summary>
		protected override void DrawDataFormatSettingsExtension()
		{
			GUILayout.Space(5f);
			
			DrawProp(dims, "Size (X, Y, Z)");
			DrawProp(varname, "Variable Name", 5f);
		}
	}
#endif

	// =========================================================================
	// Main Class
	// =========================================================================
	public class ReadRAW : ReadModuleTemplate
	{
		public Vector3Int dims;
		public string varname = string.Empty;

		private int loadVersion;

		private const int LegacyAbcFlowMarker = 0x00000FFF;

#if UNITY_EDITOR
		/// <summary>
		/// Resets the component to its default values and applies component reordering.
		/// </summary>
		protected override void Reset()
		{
			// Execute the base class component reordering logic.
			base.Reset();

			sourceType = DataSourceType.FILE;

			useUndefMenu      = true;
			undef             = 0f;
			usePrecisionMenu  = true;
			useByteswapMenu   = true;
			useHeaderSkipMenu = true;
		}
#endif

		/// <summary>
		/// Overrides the base class method. Initializes module-specific settings (e.g., rotation for Z-axis upward).
		/// </summary>
		public override void InitModule()
		{
			// The upper direction is defined as the Z-axis in VFIVE.
			transform.rotation = Quaternion.AngleAxis(90, new Vector3(1, 0, 0));
		}

		private void Update()
		{
			CheckCurrentStep();
			if (activation.GetParameterChanged() != ModuleState.PARAMETER_CHANGED) return;

			GetParameters();
			// RAW keeps the previous data during loading and notifies children only after publication.
			BodyFunc();
			activation.SetParameterChanged(ModuleState.UNCHANGED);
		}

		/// <summary>
		/// Overrides the base class method. The main execution function of the module that triggers the data loading.
		/// </summary>
		public override int BodyFunc()
		{
			int requestVersion = ++loadVersion;
			if (string.IsNullOrEmpty(dataSource)) return 0;

			StartCoroutine(LoadData(requestVersion));
			return 1;
		}

		/// <summary>
		/// Coroutine that orchestrates the raw binary data loading, parsing, and application processes.
		/// </summary>
		IEnumerator LoadData(int requestVersion)
		{
			Vector3Int gridDims = dims;
			long planeSize = (long)gridDims.x * gridDims.y;
			if (gridDims.x <= 0 || gridDims.y <= 0 || gridDims.z <= 0 ||
			    planeSize > int.MaxValue / gridDims.z)
			{
				Debug.LogError("[ReadRAW] Grid dimensions must be positive and fit in the supported point count.");
				yield break;
			}

			int expectedCount = (int)(planeSize * gridDims.z);
			Precision inputPrecision = precision;
			bool inputByteswap = byteswap;
			bool inputSkipHeader = skipHeader;
			int inputHeaderBytes = inputSkipHeader ? headerBytes : 0;
			int bytesPerValue = inputPrecision == Precision.DOUBLE ? sizeof(double) : sizeof(float);
			long payloadByteCount = (long)expectedCount * bytesPerValue;
			long expectedByteCount = inputHeaderBytes + payloadByteCount;
			if (inputHeaderBytes < 0 || expectedByteCount > int.MaxValue)
			{
				Debug.LogError("[ReadRAW] The header and values must fit in the supported binary input size.");
				yield break;
			}

			string path = dataSource;
			byte[] rawData = null;
			if (Application.platform == RuntimePlatform.Android ||
			    Application.platform == RuntimePlatform.WebGLPlayer || path.Contains("://"))
			{
				yield return StartCoroutine(FetchBinaryRoutine(path, data => rawData = data));
				if (requestVersion != loadVersion) yield break;
				if (rawData == null)
				{
					Debug.LogError($"[ReadRAW] No binary data was loaded from {path}.");
					yield break;
				}
			}
			else
			{
				string absolutePath = Path.IsPathRooted(path) ? path : Path.Combine(Application.streamingAssetsPath, path);
				Task<byte[]> loadTask = Task.Run(() => File.ReadAllBytes(absolutePath));
				yield return new WaitUntil(() => loadTask.IsCompleted);
				if (requestVersion != loadVersion) yield break;
				if (loadTask.IsFaulted)
				{
					Debug.LogError($"[ReadRAW] Load Error: {loadTask.Exception.InnerException.Message}");
					yield break;
				}
				rawData = loadTask.Result;
			}

			if (rawData.LongLength != expectedByteCount)
			{
				if (inputHeaderBytes != sizeof(int) || rawData.LongLength != expectedByteCount + sizeof(int))
				{
					Debug.LogError($"[ReadRAW] Expected {expectedByteCount} bytes or a supported pair of record markers, but read {rawData.LongLength} from {path}.");
					yield break;
				}

				int firstMarker = ReadRecordMarker(rawData, 0, inputByteswap);
				int lastMarker = ReadRecordMarker(rawData, (int)expectedByteCount, inputByteswap);
				// The legacy big-endian DOUBLE ABC flow files use the same fixed marker for different payload sizes.
				bool legacyMarker = inputPrecision == Precision.DOUBLE && inputByteswap && firstMarker == LegacyAbcFlowMarker;
				if (firstMarker != lastMarker || (firstMarker != payloadByteCount && !legacyMarker))
				{
					Debug.LogError($"[ReadRAW] Invalid record markers in {path}: {firstMarker} and {lastMarker} for a {payloadByteCount}-byte payload.");
					yield break;
				}
			}

			Task<List<float>> parseTask = Task.Run(() => ParseBinaryToFloatList(
				rawData, expectedCount, inputPrecision, inputByteswap, inputSkipHeader, inputHeaderBytes));
			yield return new WaitUntil(() => parseTask.IsCompleted);
			if (requestVersion != loadVersion) yield break;
			if (parseTask.IsFaulted)
			{
				Debug.LogError($"[ReadRAW] Parse Error: {parseTask.Exception.InnerException.Message}");
				yield break;
			}

			List<float> loadedValues = parseTask.Result;
			if (loadedValues == null || loadedValues.Count != expectedCount)
			{
				Debug.LogError($"[ReadRAW] Expected {expectedCount} values but decoded {loadedValues?.Count ?? 0}.");
				yield break;
			}

			df.dataLoaded = false;
			GenerateAndSetDataField(gridDims, loadedValues);
			DataElement[] loadedElements = df.elements;

			yield return StartCoroutine(CalcStatsForCurrentElementsRoutine());

			if (df.elements == loadedElements) ApplyLoadedData();
		}

		private static int ReadRecordMarker(byte[] data, int offset, bool byteSwap)
		{
			// Match the shared decoder: byte swap reads big-endian data, otherwise use native order.
			return byteSwap
				? BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset, sizeof(int)))
				: BitConverter.ToInt32(data, offset);
		}

		/// <summary>
		/// Generates coordinates based on the specified dimensions and sets the loaded values to the DataField.
		/// </summary>
		private void GenerateAndSetDataField(Vector3Int gridDims, List<float> values)
		{
			var coords = new List<float>[4]; // X, Y, Z axes and an empty fourth slot.

			for (int i = 0; i < 4; i++)
			{
				coords[i] = new List<float>();
			}

			// Set the coordinate of each axis as uniform data
			for (int i = 0; i < 3; i++)
			{
				for (int n = 0; n < gridDims[i]; n++)
				{
					coords[i].Add((float)n);
				}
			}

			df.CreateElements(1);
			df.elements[0].SetDims(gridDims);
			df.elements[0].SetFieldType(FieldType.UNIFORM);
			df.elements[0].SetCoords(coords);
			if (useUndef)
			{
				df.elements[0].SetUndef(undef);
			}
			df.elements[0].SetValues(values);
			df.elements[0].SetVarName(varname);
			df.elements[0].SetActive(true);
		}
	}
}