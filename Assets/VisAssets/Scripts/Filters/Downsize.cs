using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace VisAssets.SciVis.Structured.Downsize
{
	using ModuleState = Activation.ModuleState;
	using FieldType   = DataElement.FieldType;

	// =========================================================================
	// Editor Extension
	// =========================================================================
#if UNITY_EDITOR
	[CustomEditor(typeof(Downsize))]
	public class DownsizeEditor : Editor
	{
		SerializedProperty targetDims, androidMaxDim;
		private bool pendingUpdate = false;

		private void OnEnable()
		{
			targetDims = serializedObject.FindProperty("targetDims");
			androidMaxDim = serializedObject.FindProperty("androidMaxDim");
		}

		public override void OnInspectorGUI()
		{
			var downsize = target as Downsize;

			serializedObject.Update();

			EditorGUI.BeginChangeCheck();

			Vector3Int previousDims = targetDims.vector3IntValue;
			Vector3Int currentDims = previousDims;
			Vector3Int inputLimits = GetInputLimits(downsize);
			int previousAndroidCap = androidMaxDim.intValue;

			GUILayout.Space(5f);

			currentDims.x = DrawRequestedSize("Requested Grid Size X", currentDims.x, inputLimits.x);

			GUILayout.Space(5f);

			currentDims.y = DrawRequestedSize("Requested Grid Size Y", currentDims.y, inputLimits.y);

			GUILayout.Space(5f);

			currentDims.z = DrawRequestedSize("Requested Grid Size Z", currentDims.z, inputLimits.z);

			GUILayout.Space(5f);

			bool dimensionsChanged = currentDims != previousDims;
			if (dimensionsChanged) targetDims.vector3IntValue = currentDims;
			if (currentDims.x > inputLimits.x || currentDims.y > inputLimits.y || currentDims.z > inputLimits.z)
			{
				EditorGUILayout.HelpBox(
					$"Saved request: {currentDims.x} × {currentDims.y} × {currentDims.z}. The controls show the dimensions available for all loaded input elements. See Data Field for each output size.",
					MessageType.Info);
			}

			// Disable modification of the Android Max Size Cap during runtime to prevent inconsistencies
			EditorGUI.BeginDisabledGroup(Application.isPlaying);
			EditorGUILayout.PropertyField(androidMaxDim, new GUIContent("Android Max Size Cap"));
			EditorGUI.EndDisabledGroup();

			GUILayout.Space(5f);

			if (EditorGUI.EndChangeCheck() && (dimensionsChanged || androidMaxDim.intValue != previousAndroidCap))
			{
				Undo.RecordObject(target, "Downsize");
				EditorUtility.SetDirty(target);

				if (EditorApplication.isPlaying)
				{
					pendingUpdate = true;
				}
			}

			EditorGUILayout.PropertyField(serializedObject.FindProperty("UIPrefab"), new GUIContent("UI Prefab"));

			GUILayout.Space(5f);

			serializedObject.ApplyModifiedProperties();

			if (pendingUpdate && GUIUtility.hotControl == 0)
			{
				pendingUpdate = false;

				if (downsize.activation != null)
				{
					downsize.activation.SetParameterChanged(ModuleState.PARAMETER_CHANGED);
				}
			}

			int DrawRequestedSize(string label, int requestedSize, int inputLimit)
			{
				int sliderMax = Mathf.Min(512, inputLimit);
				int displayedSize = Mathf.Clamp(requestedSize, 1, inputLimit);
				using (new EditorGUILayout.HorizontalScope())
				{
					EditorGUILayout.PrefixLabel(label);

					// Clamp the controls for the current input without changing the saved request on redraw.
					EditorGUI.BeginChangeCheck();
					float sliderValue = GUILayout.HorizontalSlider(Mathf.Min(displayedSize, sliderMax), 1, sliderMax);
					if (EditorGUI.EndChangeCheck())
						displayedSize = requestedSize = Mathf.RoundToInt(sliderValue);

					EditorGUI.BeginChangeCheck();
					int enteredSize = EditorGUILayout.IntField(displayedSize, GUILayout.Width(EditorGUIUtility.fieldWidth));
					if (EditorGUI.EndChangeCheck() && enteredSize <= inputLimit)
						requestedSize = Mathf.Max(1, enteredSize);

					return requestedSize;
				}
			}
		}

		private static Vector3Int GetInputLimits(Downsize downsize)
		{
			var limits = new Vector3Int(int.MaxValue, int.MaxValue, int.MaxValue);
			var parentField = downsize.pdf;
			if (parentField == null && downsize.transform.parent != null)
				parentField = downsize.transform.parent.GetComponent<DataField>();
			if (parentField == null || !parentField.dataLoaded || parentField.elements == null) return limits;

			foreach (var element in parentField.elements)
			{
				if (element == null || !element.isActive || !Downsize.IsSupportedGrid(element.fieldType)) continue;
				int[] dims = element.dims;
				if (dims == null || dims.Length != 3 || dims[0] <= 0 || dims[1] <= 0 || dims[2] <= 0) continue;
				limits.x = Mathf.Min(limits.x, dims[0]);
				limits.y = Mathf.Min(limits.y, dims[1]);
				limits.z = Mathf.Min(limits.z, dims[2]);
			}
			return limits;
		}
	}
#endif

	// =========================================================================
	// Main Class
	// =========================================================================
	[System.Serializable]
	public class Downsize : FilterModuleTemplate
	{
		[SerializeField]
		public Vector3Int targetDims = new Vector3Int(50, 50, 50);

		[Tooltip("Maximum grid size per axis for Android builds (prevents memory exhaustion).")]
		public int androidMaxDim = 100;

		[HideInInspector] public List<int> activeElements = new List<int>();
		[HideInInspector] public Vector3Int maxDataDims = new Vector3Int(100, 100, 100);
		private bool syncingUI;

		// ==========================================================
		// uGUI Compatibility Properties & Methods
		// ==========================================================

		/// <summary>
		/// Compatibility property for external uGUI scripts (e.g., IPSlider, IPValue) to access and modify the target dimensions.
		/// </summary>
		public Vector3Int idims
		{
			get { return targetDims; }
			set { targetDims = value; }
		}

		public override void InitModule()
		{
			activeElements = new List<int>();
		}

		public override int BodyFunc()
		{
			var sourceField = pdf;
			var sourceElements = sourceField?.elements;
			if (sourceElements == null || sourceElements.Length == 0) return 0;

			DataElement[] output;
			try
			{
				for (int i = 0; i < sourceElements.Length; i++)
				{
					var source = sourceElements[i];
					if (source == null) throw new ArgumentException($"Element {i} is missing.");
					if (source.isActive && IsSupportedGrid(source.fieldType)) ValidateInput(source, i);
				}

				output = new DataElement[sourceElements.Length];
				for (int i = 0; i < sourceElements.Length; i++)
				{
					var source = sourceElements[i];
					if (source.isActive && IsSupportedGrid(source.fieldType))
					{
						output[i] = ProcessElement(source);
					}
					else
					{
						if (source.isActive)
							Debug.LogWarning($"[Downsize] Skipped downsizing for Element {i} due to unsupported FieldType ({source.fieldType}).");

						var inactive = source.Clone();
						inactive.SetActive(false);
						if (inactive.values == null) inactive.ClearValues();
						output[i] = inactive;
					}
				}

				activeElements.Capacity = Math.Max(activeElements.Capacity, output.Length);
			}
			catch (Exception ex)
			{
				Debug.LogError($"[Downsize] {ex.Message}");
				return 0;
			}

			df.elements = output;
			df.coordinateSystem = sourceField.coordinateSystem;
			df.upAxis = sourceField.upAxis;
			df.scale = sourceField.scale;
			df.offset = sourceField.offset;

			activeElements.Clear();
			for (int i = 0; i < output.Length; i++)
			{
				if (output[i].isActive) activeElements.Add(i);
			}

			return 1;
		}

		public override void ReSetParameters()
		{
			var elements = pdf?.elements;
			int[] dims = elements != null && elements.Length > 0 ? elements[0]?.dims : null;
			if (dims != null && dims.Length == 3 && dims[0] > 0 && dims[1] > 0 && dims[2] > 0)
			{
				maxDataDims = new Vector3Int(dims[0], dims[1], dims[2]);
			}
		}

		public override void SetParameters()
		{
		}

		public override void ResetUI()
		{
			if (UIPanel == null || pdf == null || pdf.elements == null || pdf.elements.Length == 0) return;

			int[] oDims = pdf.elements[0]?.dims;
			if (oDims == null || oDims.Length != 3 || oDims[0] <= 0 || oDims[1] <= 0 || oDims[2] <= 0) return;

			string[] axes = { "X", "Y", "Z" };
			int[] limits = { oDims[0], oDims[1], oDims[2] };
			int[] currentVals = { targetDims.x, targetDims.y, targetDims.z };

			syncingUI = true;
			try
			{
				for (int i = 0; i < 3; i++)
				{
					Transform sliderTransform = UIPanel.transform.Find($"{axes[i]}/Slider");
					if (sliderTransform == null) continue;
					Slider slider = sliderTransform.GetComponent<Slider>();
					if (slider == null) continue;
					slider.minValue = 1;
					slider.maxValue = limits[i];
					slider.value = currentVals[i];
				}
			}
			finally
			{
				syncingUI = false;
			}
		}

		/// <summary>
		/// Updates the target dimensions from external uGUI components, clamps them to valid ranges, and triggers an update.
		/// </summary>
		public void SetDims(int[] ndims)
		{
			if (syncingUI || ndims == null || ndims.Length < 3) return;
/*
			int maxX = int.MaxValue; int maxY = int.MaxValue; int maxZ = int.MaxValue;

			if (pdf != null && pdf.dataLoaded && pdf.elements != null && pdf.elements.Length > 0)
			{
				int[] oDims = pdf.elements[0].dims;
				if (oDims != null && oDims.Length >= 3)
				{
					maxX = oDims[0];
					maxY = oDims[1];
					maxZ = oDims[2];
				}
			}

			targetDims.x = Mathf.Clamp(ndims[0], 1, maxX);
			targetDims.y = Mathf.Clamp(ndims[1], 1, maxY);
			targetDims.z = Mathf.Clamp(ndims[2], 1, maxZ);
*/
			targetDims.x = Mathf.Clamp(ndims[0], 1, maxDataDims.x);
			targetDims.y = Mathf.Clamp(ndims[1], 1, maxDataDims.y);
			targetDims.z = Mathf.Clamp(ndims[2], 1, maxDataDims.z);

			if (activation != null)
			{
				activation.SetParameterChanged(ModuleState.PARAMETER_CHANGED);
			}
		}

		internal static bool IsSupportedGrid(FieldType fieldType)
		{
			return fieldType == FieldType.UNIFORM || fieldType == FieldType.RECTILINEAR || fieldType == FieldType.IRREGULAR;
		}

		private static void ValidateInput(DataElement source, int index)
		{
			int[] dims = source.dims;
			if (dims == null || dims.Length != 3 || dims[0] <= 0 || dims[1] <= 0 || dims[2] <= 0)
				throw new ArgumentException($"Element {index} requires three positive grid dimensions.");

			long pointCount = checked((long)dims[0] * dims[1] * dims[2]);
			if (pointCount > int.MaxValue || !source.HasValues || source.ValueCount != pointCount)
				throw new ArgumentException($"Element {index} has {source.ValueCount} values for {pointCount} grid points.");

			var coords = source.coords;
			if (source.fieldType == FieldType.IRREGULAR)
			{
				if (coords == null || coords.Length < 4 || coords[3] == null || coords[3].Length != 3L * pointCount)
					throw new ArgumentException($"Element {index} has an invalid XYZ coordinate array.");
			}
			else
			{
				if (coords == null || coords.Length < 3)
					throw new ArgumentException($"Element {index} is missing axis coordinates.");

				for (int axis = 0; axis < 3; axis++)
				{
					if (coords[axis] == null || coords[axis].Length != dims[axis])
						throw new ArgumentException($"Element {index} has an invalid coordinate array for axis {axis}.");
				}
			}
		}

		private static float ReadValue(DataElement source, float[] values, int index)
		{
			return values != null ? values[index] : source.GetValue(index);
		}

		/// <summary>
		/// Core logic for downsizing a single data element using trilinear interpolation.
		/// Handles both rectilinear and irregular grids.
		/// </summary>
		private DataElement ProcessElement(DataElement src)
		{
			DataElement dst = src.Clone();
			dst.SetActive(false);

			int[] oDims = src.dims;
			int[] nDims = new int[3];

			int capX = targetDims.x; int capY = targetDims.y; int capZ = targetDims.z;
#if UNITY_ANDROID && !UNITY_EDITOR
			capX = Mathf.Min(capX, androidMaxDim);
			capY = Mathf.Min(capY, androidMaxDim);
			capZ = Mathf.Min(capZ, androidMaxDim);
#endif
			nDims[0] = Mathf.Clamp(capX, 1, oDims[0]);
			nDims[1] = Mathf.Clamp(capY, 1, oDims[1]);
			nDims[2] = Mathf.Clamp(capZ, 1, oDims[2]);

			int pointCount = checked(nDims[0] * nDims[1] * nDims[2]);
			int xyzCount = src.fieldType == FieldType.IRREGULAR ? checked(pointCount * 3) : 0;
			dst.SetDims(nDims[0], nDims[1], nDims[2]);

			List<float>[] icoords = new List<float>[4];
			icoords[0] = new List<float>(nDims[0]);
			icoords[1] = new List<float>(nDims[1]);
			icoords[2] = new List<float>(nDims[2]);
			icoords[3] = new List<float>(xyzCount);

			float[] newValues = new float[pointCount];
			float[] sourceValues = src.values;
			int outputIndex = 0;
			int sx = oDims[0];
			// The validated point count bounds every X-fast input index and row/plane offset.
			int planeStride = sx * oDims[1];

			// ==========================================================
			// Branch 1: Rectilinear or Uniform Grid (Interpolation in physical space)
			// ==========================================================
			if (src.fieldType == FieldType.RECTILINEAR || src.fieldType == FieldType.UNIFORM)
			{
				for (int i = 0; i < 3; i++)
				{
					float imin = src.coords[i].First();
					float imax = src.coords[i].Last();
					float delta = (nDims[i] > 1) ? (imax - imin) / (nDims[i] - 1) : 0;

					for (int j = 0; j < nDims[i]; j++)
					{
						icoords[i].Add(imin + delta * j);
					}
				}

				int[][] idx = new int[3][];
				for (int n = 0; n < 3; n++)
				{
					idx[n] = new int[nDims[n]];
					float[] coord = src.coords[n];
					bool ascending = coord.First() < coord.Last();

					for (int j = 0; j < nDims[n]; j++)
					{
						idx[n][j] = Mathf.Max(0, oDims[n] - 2);

						for (int i = 0; i < oDims[n] - 1; i++)
						{
							if (ascending ? coord[i + 1] >= icoords[n][j] : coord[i + 1] <= icoords[n][j])
							{
								idx[n][j] = i;
								break;
							}
						}
					}
				}

				for (int k = 0; k < nDims[2]; k++)
				{
					for (int j = 0; j < nDims[1]; j++)
					{
						for (int i = 0; i < nDims[0]; i++)
						{
							int xa = idx[0][i];
							int xb = (xa == oDims[0] - 1) ? xa : xa + 1;
							int ya = idx[1][j];
							int yb = (ya == oDims[1] - 1) ? ya : ya + 1;
							int za = idx[2][k];
							int zb = (oDims[2] == 1 || za == oDims[2] - 1) ? za : za + 1;

							float x0 = src.coords[0][xa];
							float x1 = src.coords[0][xb];
							float y0 = src.coords[1][ya];
							float y1 = src.coords[1][yb];
							float z0 = src.coords[2][za];
							float z1 = src.coords[2][zb];

							float v0 = ReadValue(src, sourceValues, (za * planeStride) + (ya * sx) + xa);
							float v1 = ReadValue(src, sourceValues, (za * planeStride) + (ya * sx) + xb);
							float v2 = ReadValue(src, sourceValues, (zb * planeStride) + (ya * sx) + xa);
							float v3 = ReadValue(src, sourceValues, (zb * planeStride) + (ya * sx) + xb);
							float v4 = ReadValue(src, sourceValues, (za * planeStride) + (yb * sx) + xa);
							float v5 = ReadValue(src, sourceValues, (za * planeStride) + (yb * sx) + xb);
							float v6 = ReadValue(src, sourceValues, (zb * planeStride) + (yb * sx) + xa);
							float v7 = ReadValue(src, sourceValues, (zb * planeStride) + (yb * sx) + xb);

							float p = 0, q = 0, r = 0;

							if (x0 != x1) p = (icoords[0][i] - x0) / (x1 - x0);
							if (y0 != y1) q = (icoords[1][j] - y0) / (y1 - y0);
							if (z0 != z1) r = (icoords[2][k] - z0) / (z1 - z0);

							bool isUndef = false; float undef = src.undef;
							if (src.useUndef && (v0 == undef || v1 == undef || v2 == undef || v3 == undef ||
								v4 == undef || v5 == undef || v6 == undef || v7 == undef))
							{
								isUndef = true;
							}

							if (isUndef)
							{
								newValues[outputIndex++] = undef;
							}
							else
							{
								double ans =
									v0 * (1 - p) * (1 - q) * (1 - r) +
									v1 *      p  * (1 - q) * (1 - r) +
									v2 * (1 - p) * (1 - q) *      r  +
									v3 *      p  * (1 - q) *      r  +
									v4 * (1 - p) *      q  * (1 - r) +
									v5 *      p  *      q  * (1 - r) +
									v6 * (1 - p) *      q  *      r  +
									v7 *      p  *      q  *      r;

								newValues[outputIndex++] = Mathf.Clamp((float)ans, src.min, src.max);
							}
						}
					}
				}
			}
			// ==========================================================
			// Branch 2: Irregular / Curvilinear Grid (Interpolation in topological space)
			// ==========================================================
			else if (src.fieldType == FieldType.IRREGULAR)
			{
				// Ratio (step size) of original array size to new array size for I, J, and K axes
				float ratioX = (nDims[0] > 1) ? (float)(oDims[0] - 1) / (nDims[0] - 1) : 0;
				float ratioY = (nDims[1] > 1) ? (float)(oDims[1] - 1) / (nDims[1] - 1) : 0;
				float ratioZ = (nDims[2] > 1) ? (float)(oDims[2] - 1) / (nDims[2] - 1) : 0;

				for (int k = 0; k < nDims[2]; k++)
				{
					float srcZ = k * ratioZ;
					GetIrregularCell(srcZ, oDims[2], out int za, out int zb, out float r);

					for (int j = 0; j < nDims[1]; j++)
					{
						float srcY = j * ratioY;
						GetIrregularCell(srcY, oDims[1], out int ya, out int yb, out float q);

						for (int i = 0; i < nDims[0]; i++)
						{
							float srcX = i * ratioX;
							GetIrregularCell(srcX, oDims[0], out int xa, out int xb, out float p);

							// Calculate the indices of the 8 surrounding vertices
							int idx0 = (za * planeStride) + (ya * sx) + xa;
							int idx1 = (za * planeStride) + (ya * sx) + xb;
							int idx2 = (zb * planeStride) + (ya * sx) + xa;
							int idx3 = (zb * planeStride) + (ya * sx) + xb;
							int idx4 = (za * planeStride) + (yb * sx) + xa;
							int idx5 = (za * planeStride) + (yb * sx) + xb;
							int idx6 = (zb * planeStride) + (yb * sx) + xa;
							int idx7 = (zb * planeStride) + (yb * sx) + xb;

							// 1. Interpolate the scalar/vector values
							float v0 = ReadValue(src, sourceValues, idx0);
							float v1 = ReadValue(src, sourceValues, idx1);
							float v2 = ReadValue(src, sourceValues, idx2);
							float v3 = ReadValue(src, sourceValues, idx3);
							float v4 = ReadValue(src, sourceValues, idx4);
							float v5 = ReadValue(src, sourceValues, idx5);
							float v6 = ReadValue(src, sourceValues, idx6);
							float v7 = ReadValue(src, sourceValues, idx7);

							bool isUndef = false;
							float undef = src.undef;

							if (src.useUndef && (v0 == undef || v1 == undef || v2 == undef || v3 == undef ||
								v4 == undef || v5 == undef || v6 == undef || v7 == undef))
							{
								isUndef = true;
							}

							if (isUndef)
							{
								newValues[outputIndex++] = undef;
							}
							else
							{
								double ans =
									v0 * (1 - p) * (1 - q) * (1 - r) +
									v1 *      p  * (1 - q) * (1 - r) +
									v2 * (1 - p) * (1 - q) *      r  +
									v3 *      p  * (1 - q) *      r  +
									v4 * (1 - p) *      q  * (1 - r) +
									v5 *      p  *      q  * (1 - r) +
									v6 * (1 - p) *      q  *      r  +
									v7 *      p  *      q  *      r;

								newValues[outputIndex++] = Mathf.Clamp((float)ans, src.min, src.max);
							}

							// 2. Interpolate the physical 3D coordinates (coords[3]: X, Y, Z)
							// Note: coords[0] to [2] are not used in IRREGULAR fields, so they are ignored
							if (src.coords.Length > 3 && src.coords[3].Length > 0)
							{
								for (int axis = 0; axis < 3; axis++)
								{
									float c0 = src.coords[3][idx0 * 3 + axis];
									float c1 = src.coords[3][idx1 * 3 + axis];
									float c2 = src.coords[3][idx2 * 3 + axis];
									float c3 = src.coords[3][idx3 * 3 + axis];
									float c4 = src.coords[3][idx4 * 3 + axis];
									float c5 = src.coords[3][idx5 * 3 + axis];
									float c6 = src.coords[3][idx6 * 3 + axis];
									float c7 = src.coords[3][idx7 * 3 + axis];

									float c_ans =
										c0 * (1 - p) * (1 - q) * (1 - r) +
										c1 *      p  * (1 - q) * (1 - r) +
										c2 * (1 - p) * (1 - q) *      r  +
										c3 *      p  * (1 - q) *      r  +
										c4 * (1 - p) *      q  * (1 - r) +
										c5 *      p  *      q  * (1 - r) +
										c6 * (1 - p) *      q  *      r  +
										c7 *      p  *      q  *      r;

									icoords[3].Add(c_ans);
								}
							}
						}
					}
				}
			}
			dst.SetCoords(icoords);
			dst.AdoptValues(newValues);
			dst.SetActive(true);
			return dst;
		}

		private static void GetIrregularCell(float position, int length, out int lower, out int upper, out float fraction)
		{
			int cell = (int)Mathf.Floor(position);
			// Float rounding can put the final sample past the last input index.
			lower = Mathf.Min(cell, length - 1);
			upper = Mathf.Min(lower + 1, length - 1);
			fraction = cell == lower ? position - lower : 0f;
		}
	}
}
