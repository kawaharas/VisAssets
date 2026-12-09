using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VisAssets
{
	[System.Serializable]
	public class DataElement
	{
		public int[]     dims;
		public int       ndim;
		public int       size;
		public int       steps;
		[System.NonSerialized]
		public float[][] coords;
		[System.NonSerialized]
		public float[]   values;
		[System.NonSerialized]
		private LargeFloatArray largeValues;
		public float     scale;
		
		public float     min;
		public float     max;
		public float     average;
		public float     variance;
		
		public string    varName;
		public bool      useUndef;
		public float     undef;
		public FieldType fieldType;
		public bool      isActive;

		public Vector3   boundMin;
		public Vector3   boundMax;

		public enum FieldType
		{
			UNIFORM,
			RECTILINEAR,
			IRREGULAR,
			UNSTRUCTURED,
			UNDEFINED
		}

		public DataElement()
		{
			dims      = new int[3] { -1, -1, -1 };
			steps     = 1;
			scale     = 1f;
			min       = float.MaxValue;
			max       = float.MinValue;
			varName   = string.Empty;
			useUndef  = false;
			fieldType = FieldType.UNDEFINED;
			isActive  = false;
		}

		public DataElement Clone()
		{
			return (DataElement)MemberwiseClone();
		}

		public void SetDims(Vector3Int d)
		{
			ndim = 3;
			size = 1;

			for (int i = 0; i < ndim; i++)
			{
				dims[i] = d[i];
				size *= dims[i];
			}
		}

		public void SetDims(List<int> d)
		{
			dims = d.ToArray();
			ndim = 3;
			size = 1;

			for (int i = 0; i < ndim; i++)
			{
				size *= dims[i];
			}
		}

		public void SetDims(int x, int y, int z)
		{
			dims = new int[3] { x, y, z };
			ndim = 3;
			size = 1;

			for (int i = 0; i < ndim; i++)
			{
				size *= dims[i];
			}
		}

		public void SetSteps(int t)
		{
			steps = t;
		}

		public void SetCoords(List<float>[] c)
		{
			if (c == null) throw new ArgumentNullException(nameof(c));
			if (c.Length != 4)
				throw new ArgumentException("Expected four coordinate lists.", nameof(c));
			for (int i = 0; i < 4; i++)
			{
				if (c[i] == null)
					throw new ArgumentException($"Coordinate list {i} is null.", nameof(c));
			}

			if (dims == null || dims.Length != 3 || dims[0] <= 0 || dims[1] <= 0 || dims[2] <= 0)
				throw new InvalidOperationException("SetCoords requires three positive grid dimensions.");

			long pointCount = checked((long)dims[0] * dims[1] * dims[2]);
			if (pointCount > int.MaxValue)
				throw new OverflowException("The grid point count exceeds Int32.MaxValue.");

			var newCoords = new float[4][];
			Vector3 newBoundMin = Vector3.zero;
			Vector3 newBoundMax = Vector3.zero;

			switch (fieldType)
			{
				case FieldType.UNIFORM:
				case FieldType.RECTILINEAR:
					for (int axis = 0; axis < 3; axis++)
					{
						if (c[axis].Count != dims[axis])
							throw new ArgumentException($"Coordinate list {axis} must contain {dims[axis]} entries.", nameof(c));

						float[] axisCoords = c[axis].ToArray();
						float axisMin = axisCoords[0];
						float axisMax = axisCoords[0];
						for (int i = 1; i < axisCoords.Length; i++)
						{
							axisMin = Mathf.Min(axisMin, axisCoords[i]);
							axisMax = Mathf.Max(axisMax, axisCoords[i]);
						}

						newCoords[axis] = axisCoords;
						newBoundMin[axis] = axisMin;
						newBoundMax[axis] = axisMax;
					}
					newCoords[3] = Array.Empty<float>();
					break;

				case FieldType.IRREGULAR:
				{
					long xyzCount = checked(pointCount * 3L);
					if (xyzCount > int.MaxValue)
						throw new OverflowException("The irregular coordinate count exceeds Int32.MaxValue.");
					if (c[3].Count != xyzCount)
						throw new ArgumentException($"Irregular coordinates must contain {xyzCount} XYZ entries.", nameof(c));

					for (int i = 0; i < 4; i++)
						newCoords[i] = c[i].ToArray();

					float[] xyz = newCoords[3];
					newBoundMin = new Vector3(xyz[0], xyz[1], xyz[2]);
					newBoundMax = newBoundMin;
					for (int i = 3; i < xyz.Length; i += 3)
					{
						var point = new Vector3(xyz[i], xyz[i + 1], xyz[i + 2]);
						newBoundMin = Vector3.Min(newBoundMin, point);
						newBoundMax = Vector3.Max(newBoundMax, point);
					}
					break;
				}

				default:
					throw new NotSupportedException($"Coordinate storage is not supported for field type {fieldType}.");
			}

			coords = newCoords;
			boundMin = newBoundMin;
			boundMax = newBoundMax;
		}

		public void SetFieldType(FieldType type)
		{
			fieldType = type;
		}

		// Legacy field writes cannot be intercepted. Use the replacement APIs and ClearValues
		// to release the previous storage. A non-null legacy array takes precedence.
		public bool HasValues => ValueCount > 0;
		public int ValueCount => values?.Length ?? largeValues?.Length ?? 0;

		public float GetValue(int linearIndex)
		{
			float[] contiguous = values;
			if (contiguous != null)
			{
				if ((uint)linearIndex >= (uint)contiguous.Length)
					throw new ArgumentOutOfRangeException(nameof(linearIndex));
				return contiguous[linearIndex];
			}

			var storage = largeValues;
			if (storage == null)
				throw new InvalidOperationException("No values have been set.");

			return storage[linearIndex];
		}

		/// <summary>
		/// Replaces the current values with completed, read-only storage without copying it.
		/// The caller controls activation after validating the rest of the element.
		/// </summary>
		public void SetLargeValues(LargeFloatArray storage)
		{
			if (storage == null) throw new ArgumentNullException(nameof(storage));
			ValidateValueCount(storage.Length, nameof(storage));

			largeValues = storage;
			values = null;
		}

		/// <summary>
		/// Replaces the current values with a completed array without copying it.
		/// After a successful call the caller must treat the array as read-only,
		/// including through any retained references.
		/// </summary>
		public void AdoptValues(float[] data)
		{
			if (data == null) throw new ArgumentNullException(nameof(data));
			ValidateValueCount(data.Length, nameof(data));

			SetContiguousValues(data);
		}

		/// <summary>
		/// Releases this element's references to all value storage.
		/// The caller controls activation and publication separately.
		/// </summary>
		public void ClearValues()
		{
			SetContiguousValues(null);
		}

		private void ValidateValueCount(int valueCount, string parameterName)
		{
			if (dims == null || dims.Length != 3 || dims[0] <= 0 || dims[1] <= 0 || dims[2] <= 0)
				throw new InvalidOperationException("Value storage requires three positive grid dimensions.");

			long pointCount = checked((long)dims[0] * dims[1] * dims[2]);
			if (pointCount > int.MaxValue)
				throw new OverflowException("The grid point count exceeds Int32.MaxValue.");
			if (pointCount != valueCount)
				throw new ArgumentException("The value count must match the grid dimensions.", parameterName);
		}

		private void SetContiguousValues(float[] data)
		{
			largeValues = null;
			values = data;
		}

		public void SetValues(List<float> v)
		{
			if (size == 0)
			{
				Debug.Log("Error in SetValues in DataElement. You must call SetDims in advance\n");
				return;
			}
			SetContiguousValues(v.ToArray());
		}

		public void SetValues(float[] v)
		{
			if (size == 0)
			{
				Debug.Log("Error in SetValues in DataElement. You must call SetDims in advance\n");
				return;
			}
			var copy = new float[v.Length];
			Array.Copy(v, copy, v.Length);
			SetContiguousValues(copy);
		}

		public void SetVarName(string str)
		{
			varName = str.Replace("\\n", " ");
		}

		public void SetUndef(float v)
		{
			useUndef = true;
			undef    = v;
		}

		public void SetActive(bool state)
		{
			isActive = state;
		}

		public Vector3 GetCoord(int ix, int iy, int iz)
		{
			if (ix < 0 || ix >= dims[0])
				throw new ArgumentOutOfRangeException(nameof(ix));
			if (iy < 0 || iy >= dims[1])
				throw new ArgumentOutOfRangeException(nameof(iy));
			if (iz < 0 || iz >= dims[2])
				throw new ArgumentOutOfRangeException(nameof(iz));

			switch (fieldType)
			{
				case FieldType.UNIFORM:
				case FieldType.RECTILINEAR:
					if (ix >= coords[0].Length)
						throw new ArgumentOutOfRangeException(nameof(ix));
					if (iy >= coords[1].Length)
						throw new ArgumentOutOfRangeException(nameof(iy));
					if (iz >= coords[2].Length)
						throw new ArgumentOutOfRangeException(nameof(iz));

					return new Vector3(coords[0][ix], coords[1][iy], coords[2][iz]);

				case FieldType.IRREGULAR:
				{
					float[] xyz = coords[3];
					long row = (long)iz * dims[1] + iy;
					long pointCount = xyz.Length / 3;
					// Check the row before multiplying by the grid width.
					if (row > pointCount / dims[0] || row * dims[0] + ix >= pointCount)
						throw new IndexOutOfRangeException("Grid point is outside the irregular coordinate array.");

					int offset = (int)((row * dims[0] + ix) * 3);
					return new Vector3(xyz[offset], xyz[offset + 1], xyz[offset + 2]);
				}

				default:
					throw new NotSupportedException($"Coordinate lookup is not supported for field type {fieldType}.");
			}
		}
	}
}