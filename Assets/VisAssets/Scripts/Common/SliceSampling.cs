using System.Runtime.CompilerServices;

namespace VisAssets.SciVis.Structured.Common
{
	/// <summary>Samples one validated element for the lifetime of a slice update.</summary>
	internal readonly struct SliceSampling
	{
		private readonly DataElement element;
		private readonly float[] values;
		private readonly bool useUndef, singleLayer, useFirst, useLast;
		private readonly float undef, ratio, inverseRatio;

		internal SliceSampling(in SlicePlan plan)
		{
			element = plan.Element;
			values = element.values;
			useUndef = element.useUndef;
			undef = element.undef;
			singleLayer = plan.SingleLayer;
			useFirst = plan.UseFirst;
			useLast = plan.UseLast;
			ratio = plan.Ratio;
			inverseRatio = plan.InverseRatio;
		}

		/// <summary>
		/// Returns false only for an input matching the enabled missing-value sentinel.
		/// On failure, value preserves the original single-layer sample (including signed
		/// zero) or the configured sentinel for two layers. Invalid accesses propagate.
		/// A computed value equal to the sentinel is still valid.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal bool TrySampleScalar(int idx0, int idx1, out float value)
		{
			float v0 = values != null ? values[idx0] : element.GetValue(idx0);
			if (singleLayer)
			{
				value = v0;
				return !useUndef || v0 != undef;
			}

			// Both inputs participate in the missing-value check, even at endpoints.
			float v1 = values != null ? values[idx1] : element.GetValue(idx1);
			if (useUndef && (v0 == undef || v1 == undef))
			{
				value = undef;
				return false;
			}

			if (useFirst) value = v0;
			else if (useLast) value = v1;
			else value = v0 * inverseRatio + v1 * ratio;
			return true;
		}
	}
}
