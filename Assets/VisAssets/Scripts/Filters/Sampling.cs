using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Profiling;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace VisAssets.SciVis.Structured.Sampling
{
	using FieldType = DataElement.FieldType;
	using ModuleState = Activation.ModuleState;

#if UNITY_EDITOR
	[CustomEditor(typeof(Sampling))]
	public class SamplingEditor : Editor
	{
		private SerializedProperty samplingSteps;

		private void OnEnable()
		{
			samplingSteps = serializedObject.FindProperty("samplingSteps");
		}

		public override void OnInspectorGUI()
		{
			serializedObject.Update();
			Vector3Int previous = samplingSteps.vector3IntValue;
			EditorGUILayout.PropertyField(samplingSteps, new GUIContent("Sampling Step (X/Y/Z)"));
			Vector3Int entered = samplingSteps.vector3IntValue;
			Vector3Int steps = new Vector3Int(Mathf.Max(1, entered.x), Mathf.Max(1, entered.y), Mathf.Max(1, entered.z));
			if (steps != entered) samplingSteps.vector3IntValue = steps;
			serializedObject.ApplyModifiedProperties();

			var sampling = (Sampling)target;
			if (Application.isPlaying && steps != previous && sampling.activation != null)
				sampling.activation.SetParameterChanged(ModuleState.PARAMETER_CHANGED);
		}
	}
#endif

	public class Sampling : FilterModuleTemplate
	{
		private const long MiB = 1L << 20;
		private const long MaxValueArrayBytes = 512 * MiB;
		private const long MaxAndroidBudgetBytes = 2048 * MiB;

		[SerializeField]
		private Vector3Int samplingSteps = Vector3Int.one;

		public override int BodyFunc()
		{
			var sourceField = pdf;
			var sourceElements = sourceField?.elements;
			if (sourceElements == null || df == null) return 0;

			Vector3Int steps = samplingSteps;
			bool identity = steps == Vector3Int.one;
			DataElement[] output;
			try
			{
				if (steps.x < 1 || steps.y < 1 || steps.z < 1)
					throw new ArgumentException("Sampling steps must be at least 1.");

				long requiredBytes = 0;
				for (int i = 0; i < sourceElements.Length; i++)
				{
					var source = sourceElements[i];
					if (source == null || !source.isActive) continue;
					ValidateInput(source, i);
					if (identity) continue;

					Vector3Int counts = GetSampledDimensions(source.dims, steps);
					requiredBytes = checked(requiredBytes + GetOutputBytes(counts, i));
				}

				if (requiredBytes > 0) ValidateMemoryBudget(requiredBytes, sourceElements, df.elements);

				output = new DataElement[sourceElements.Length];
				for (int i = 0; i < sourceElements.Length; i++)
				{
					var source = sourceElements[i];
					output[i] = source != null && source.isActive && !identity
						? SampleElement(source, steps)
						: source?.Clone() ?? new DataElement();
				}
			}
			catch (Exception ex)
			{
				Debug.LogError($"[Sampling] {ex.Message}");
				return 0;
			}

			df.elements = output;
			df.coordinateSystem = sourceField.coordinateSystem;
			df.upAxis = sourceField.upAxis;
			df.scale = sourceField.scale;
			df.offset = sourceField.offset;
			return 1;
		}

		private static void ValidateInput(DataElement source, int index)
		{
			if (source.fieldType != FieldType.UNIFORM && source.fieldType != FieldType.RECTILINEAR)
				throw new NotSupportedException($"Element {index}: {source.fieldType} grids are not supported. Sampling requires UNIFORM or RECTILINEAR.");

			int[] dims = source.dims;
			if (dims == null || dims.Length != 3 || dims[0] < 1 || dims[1] < 1 || dims[2] < 1)
				throw new ArgumentException($"Element {index} requires three positive grid dimensions.");

			long pointCount = checked((long)dims[0] * dims[1] * dims[2]);
			if (pointCount > int.MaxValue || source.ValueCount != pointCount)
				throw new ArgumentException($"Element {index} has {source.ValueCount} values for {pointCount} grid points.");

			for (int axis = 0; axis < 3; axis++)
			{
				if (source.coords == null || source.coords.Length <= axis || source.coords[axis]?.Length != dims[axis])
					throw new ArgumentException($"Element {index} has an invalid coordinate array for axis {axis}.");
			}
		}

		private static long GetOutputBytes(Vector3Int counts, int index)
		{
			long pointCount = checked((long)counts.x * counts.y * counts.z);
			long valueBytes = checked(pointCount * sizeof(float));
			if (pointCount > int.MaxValue || valueBytes > MaxValueArrayBytes)
				throw new InvalidOperationException($"Element {index} would need a {valueBytes / (double)MiB:F1} MiB contiguous value array. The limit is {MaxValueArrayBytes / MiB} MiB. Increase Sampling Step.");

			// SetCoords copies the sampled axis lists into the completed element.
			return checked(valueBytes + ((long)counts.x + counts.y + counts.z) * 2 * sizeof(float));
		}

		private static void ValidateMemoryBudget(long requiredBytes, DataElement[] input, DataElement[] previousOutput)
		{
			long ramBytes = (long)SystemInfo.systemMemorySize * MiB;
			long budget = MaxValueArrayBytes;
			if (ramBytes > 0)
			{
				budget = Application.platform == RuntimePlatform.Android
					? Math.Min(MaxAndroidBudgetBytes, ramBytes / 3)
					: ramBytes - ramBytes / 4;
			}

			// Use the larger estimate so Unity-tracked allocations and known values are not added twice.
			long residentBytes = checked(GetValueBytes(input) + GetValueBytes(previousOutput));
			long retainedBytes = Math.Max(residentBytes, Profiler.GetTotalAllocatedMemoryLong());
			if (requiredBytes > budget - retainedBytes)
				throw new InvalidOperationException($"Estimated memory after sampling is {(requiredBytes + retainedBytes) / (double)MiB:F1} MiB. The budget is {budget / MiB} MiB. Increase Sampling Step.");
		}

		private static long GetValueBytes(DataElement[] elements)
		{
			long bytes = 0;
			if (elements != null)
			{
				foreach (var element in elements)
					bytes = checked(bytes + (long)(element?.ValueCount ?? 0) * sizeof(float));
			}
			return bytes;
		}

		private static Vector3Int GetSampledDimensions(int[] dims, Vector3Int steps)
		{
			return new Vector3Int(GetSampleCount(dims[0], steps.x),
			                      GetSampleCount(dims[1], steps.y),
			                      GetSampleCount(dims[2], steps.z));
		}

		private static int GetSampleCount(int length, int step)
		{
			int last = length - 1;
			return 1 + last / step + (last % step == 0 ? 0 : 1);
		}

		private static int GetSourceIndex(int index, int count, int length, int step)
		{
			return index == count - 1 ? length - 1 : index * step;
		}

		private static DataElement SampleElement(DataElement source, Vector3Int steps)
		{
			int[] dims = source.dims;
			Vector3Int counts = GetSampledDimensions(dims, steps);
			var coords = new List<float>[4];
			bool uniform = source.fieldType == FieldType.UNIFORM;
			for (int axis = 0; axis < 3; axis++)
			{
				int count = counts[axis];
				var samples = new List<float>(count);
				var axisCoords = source.coords[axis];
				for (int i = 0; i < count; i++)
					samples.Add(axisCoords[GetSourceIndex(i, count, dims[axis], steps[axis])]);
				coords[axis] = samples;

				if (uniform && count > 2)
				{
					double spacing = (double)samples[1] - samples[0];
					for (int i = 2; i < count; i++)
					{
						if ((double)samples[i] - samples[i - 1] == spacing) continue;
						uniform = false;
						break;
					}
				}
			}
			coords[3] = new List<float>();

			var values = new float[checked(counts.x * counts.y * counts.z)];
			var contiguous = source.values;
			int outputIndex = 0;
			for (int iz = 0; iz < counts.z; iz++)
			{
				int z = GetSourceIndex(iz, counts.z, dims[2], steps.z);
				for (int iy = 0; iy < counts.y; iy++)
				{
					int y = GetSourceIndex(iy, counts.y, dims[1], steps.y);
					// Input validation bounds every row and index by the Int32 value count.
					int row = (z * dims[1] + y) * dims[0];
					for (int ix = 0; ix < counts.x; ix++)
					{
						int index = row + GetSourceIndex(ix, counts.x, dims[0], steps.x);
						values[outputIndex++] = contiguous != null ? contiguous[index] : source.GetValue(index);
					}
				}
			}

			var output = source.Clone();
			output.SetActive(false);
			output.SetDims(counts.x, counts.y, counts.z);
			output.SetFieldType(uniform ? FieldType.UNIFORM : FieldType.RECTILINEAR);
			output.SetCoords(coords);
			output.AdoptValues(values);
			UpdateStatistics(output, values);
			output.SetActive(true);
			return output;
		}

		private static void UpdateStatistics(DataElement output, float[] values)
		{
			float min = float.MaxValue;
			float max = float.MinValue;
			double sum = 0;
			double sumSq = 0;
			long count = 0;
			foreach (float value in values)
			{
				if (output.useUndef && Math.Abs(value - output.undef) < 1e-4f) continue;
				if (value < min) min = value;
				if (value > max) max = value;
				sum += value;
				sumSq += (double)value * value;
				count++;
			}

			// Match the reader statistics policy when every selected value is undefined.
			if (count == 0) return;
			output.min = min;
			output.max = max;
			output.average = (float)(sum / count);
			output.variance = (float)(sumSq / count - output.average * output.average);
		}
	}
}
