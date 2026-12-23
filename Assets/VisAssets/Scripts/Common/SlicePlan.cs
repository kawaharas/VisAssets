using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace VisAssets.SciVis.Structured.Common
{
	using FieldType = DataElement.FieldType;

	/// <summary>Geometry and value offsets for one update of a validated structured grid.</summary>
	internal readonly struct SlicePlan
	{
		internal readonly DataElement Element;
		internal readonly int Axis, Width, Height, Depth, Interval;
		internal readonly int BaseOffset, ColumnStride, RowStride, LayerStride;
		internal readonly float Ratio, InverseRatio;
		internal readonly bool SingleLayer, UseFirst, UseLast;

		// The caller validates dimensions, value count and coordinate storage before planning.
		internal SlicePlan(DataElement element, SliceHelper helper)
		{
			Element = element;
			Axis = helper.axis;
			helper.GetSliceDimensions(element, out Width, out Height, out Depth);
			Interval = helper.GetIndexOfCuttingEdge(element, out Ratio);
			if (Interval < 0)
				throw new InvalidOperationException($"Negative slice interval. Axis={Axis}, Interval={Interval}, Depth={Depth}.");
			if (Interval >= Math.Max(1, Depth - 1))
				throw new InvalidOperationException($"Slice interval at or above the exclusive limit. Axis={Axis}, Interval={Interval}, Depth={Depth}.");
			if (float.IsNaN(Ratio))
				throw new InvalidOperationException($"Slice ratio is NaN. Axis={Axis}, Interval={Interval}.");
			if (float.IsInfinity(Ratio))
				throw new InvalidOperationException($"Slice ratio is {(Ratio > 0 ? "+Infinity" : "-Infinity")}. Axis={Axis}, Interval={Interval}.");

			SingleLayer = Depth == 1;
			InverseRatio = 1f - Ratio;
			// RECTILINEAR always uses the interpolation formula, including at endpoints.
			bool useEndpoints = element.fieldType != FieldType.RECTILINEAR;
			UseFirst = useEndpoints && helper.value == helper.value_min;
			UseLast = useEndpoints && helper.value == helper.value_max;

			// X varies fastest. A single layer has no second sample.
			int nx = element.dims[0];
			int planeStride = checked(nx * element.dims[1]);
			ColumnStride = Axis == 0 ? nx : 1;
			RowStride = Axis == 2 ? nx : planeStride;
			LayerStride = SingleLayer ? 0 : (Axis == 0 ? 1 : (Axis == 1 ? nx : planeStride));

			// Nonnegative strides make the last upper sample the maximum index.
			long first = (long)Interval * LayerStride;
			long last = checked(first + (long)(Height - 1) * RowStride +
				(long)(Width - 1) * ColumnStride + LayerStride);
			if (first < 0)
				throw new InvalidOperationException($"Negative first slice index. Axis={Axis}, First={first}, Last={last}.");
			if (last >= element.ValueCount)
				throw new InvalidOperationException($"Last slice index out of range. Axis={Axis}, First={first}, Last={last}, ValueCount={element.ValueCount}.");
			BaseOffset = checked((int)first);
		}
	}

	/// <summary>Per-slice coordinate access without copying axis or point arrays.</summary>
	internal readonly struct SliceCoordinates
	{
		private readonly DataElement element;
		private readonly int axis, idx, stepX, stepY, stepZ;
		private readonly float ratio, cut, inPlaneZero;
		private readonly bool singleLayer;
		private readonly float[] columns, rows;

		internal SliceCoordinates(in SlicePlan plan)
		{
			element = plan.Element;
			axis = plan.Axis;
			idx = plan.Interval;
			stepX = axis == 0 ? 1 : 0;
			stepY = axis == 1 ? 1 : 0;
			stepZ = axis == 2 ? 1 : 0;
			ratio = plan.Ratio;
			singleLayer = plan.SingleLayer;
			// Match v + (v - v) * ratio even for -0. A single layer keeps the original sign.
			inPlaneZero = singleLayer ? -0f : 0f * ratio;
			columns = rows = null;
			cut = 0f;
			if (element.fieldType == FieldType.IRREGULAR) return;

			var coords = element.coords;
			columns = coords[axis == 0 ? 1 : 0];
			rows = coords[axis == 2 ? 1 : 2];
			float[] depth = coords[axis];
			cut = depth[idx];
			if (singleLayer) return;

			cut = cut + (depth[idx + 1] - cut) * ratio;
			// Keep the original vector arithmetic for non-finite in-plane coordinates.
			if (!HasFiniteSliceAxis(columns, plan.Width) || !HasFiniteSliceAxis(rows, plan.Height))
				columns = rows = null;
		}

		private static bool HasFiniteSliceAxis(float[] axis, int count)
		{
			for (int i = 0; i < count; i++)
				if (float.IsNaN(axis[i]) || float.IsInfinity(axis[i])) return false;
			return true;
		}

		internal float GetRowCoordinate(int j) => rows != null ? rows[j] + inPlaneZero : 0f;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal Vector3 GetPosition(int i, int j, float row)
		{
			if (columns == null) return GetInterpolatedPosition(i, j);
			float column = columns[i] + inPlaneZero;
			return axis == 0 ? new Vector3(cut, column, row) :
				axis == 1 ? new Vector3(column, cut, row) : new Vector3(column, row, cut);
		}

		private Vector3 GetInterpolatedPosition(int i, int j)
		{
			int ix = axis == 0 ? idx : i;
			int iy = axis == 0 ? i : (axis == 1 ? idx : j);
			int iz = axis == 2 ? idx : j;
			Vector3 pos = element.GetCoord(ix, iy, iz);
			if (singleLayer) return pos;

			Vector3 next = element.GetCoord(ix + stepX, iy + stepY, iz + stepZ);
			return pos + (next - pos) * ratio;
		}
	}
}
