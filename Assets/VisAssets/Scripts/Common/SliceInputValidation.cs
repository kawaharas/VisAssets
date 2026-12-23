namespace VisAssets.SciVis.Structured.Common
{
	using FieldType = DataElement.FieldType;

	/// <summary>Checks grid storage and axis bounds without inspecting coordinate values.</summary>
	internal static class SliceInputValidation
	{
		internal static bool IsValid(DataElement element, int axis)
		{
			if (element == null || !element.isActive || !element.HasValues || (uint)axis >= 3) return false;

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
	}
}
