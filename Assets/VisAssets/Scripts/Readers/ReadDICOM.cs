using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace VisAssets.SciVis.Structured.DataLoader
{
	using FieldType = DataElement.FieldType;
	using ModuleState = Activation.ModuleState;

	/// <summary>
	/// Represents a single metadata entry (Tag and Value) extracted from a DICOM file.
	/// </summary>
	[System.Serializable]
	public struct DicomMetaEntry
	{
		public string Tag;
		public string Value;
	}

	/// <summary>
	/// Handles the parsing and storage of DICOM header metadata and 3D pixel data.
	/// </summary>
	public class DicomData
	{
		public Dictionary<string, string> MetaData { get; private set; } = new Dictionary<string, string>();
		public int Width { get; private set; } = 0;
		public int Height { get; private set; } = 0;
		public int Depth { get; private set; } = 1;
		public int BitsAllocated { get; private set; } = 16;
		public float[,,] ImageData3D { get; private set; }
		public int PixelRepresentation { get; private set; } = 0;
		public float PixelSpacingX { get; private set; } = 1.0f;
		public float PixelSpacingY { get; private set; } = 1.0f;
		public float SliceThickness { get; private set; } = 1.0f;
		public int InstanceNumber { get; private set; } = 0;

		private Encoding currentEncoding;
		private int samplesPerPixel = 1;

		/// <summary>
		/// Parses the raw byte array of a DICOM file, extracting metadata and pixel data.
		/// </summary>
		public bool Parse(byte[] rawBytes, string defaultEncodingName = "shift_jis")
		{
			if (rawBytes == null || rawBytes.Length < 132) return false;

			try
			{
				currentEncoding = Encoding.GetEncoding(defaultEncodingName);
			}
			catch
			{
				currentEncoding = Encoding.UTF8;
			}

			using (MemoryStream ms = new MemoryStream(rawBytes))
			using (BinaryReader reader = new BinaryReader(ms))
			{
				ms.Seek(128, SeekOrigin.Begin);
				if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "DICM") return false;

				while (ms.Position < ms.Length)
				{
					ushort group = reader.ReadUInt16();
					ushort element = reader.ReadUInt16();
					string tagName = GetReadableTagName(group, element);

					long length = 0;
					long currentPos = ms.Position;
					string vrObj = Encoding.ASCII.GetString(reader.ReadBytes(2));
					
					if (char.IsUpper(vrObj[0]) && char.IsUpper(vrObj[1]))
					{
						if (vrObj == "OB" || vrObj == "OW" || vrObj == "SQ" || vrObj == "UN")
						{
							reader.ReadUInt16();
							length = reader.ReadUInt32();
						}
						else
						{
							length = reader.ReadUInt16();
						}
					}
					else
					{
						ms.Position = currentPos;
						length = reader.ReadUInt32();
					}

					if (group == 0x0002 && element == 0x0000) 
					{
						byte[] valBytes = reader.ReadBytes((int)length);
						if (length == 4)
						{
							MetaData[tagName] = BitConverter.ToUInt32(valBytes, 0).ToString();
						}
						else
						{
							MetaData[tagName] = $"[Data Size: {length}]";
						}
					}
					else if (group == 0x0002 && element == 0x0001) 
					{
						byte[] valBytes = reader.ReadBytes((int)length);
						MetaData[tagName] = BitConverter.ToString(valBytes);
					}
					else if (group == 0x0008 && element == 0x0005) 
					{
						byte[] valBytes = reader.ReadBytes((int)length);
						string charSet = Encoding.ASCII.GetString(valBytes).Trim('\0', ' ');
						MetaData[tagName] = charSet;
						UpdateEncodingFromDicomTag(charSet);
					}
					else if (group == 0x0018 && element == 0x0050) 
					{
						byte[] valBytes = reader.ReadBytes((int)length);
						string thicknessStr = Encoding.ASCII.GetString(valBytes).Trim('\0', ' ');
						MetaData[tagName] = thicknessStr;
						if (float.TryParse(thicknessStr, System.Globalization.NumberStyles.Any,
							System.Globalization.CultureInfo.InvariantCulture, out float t))
						{
							SliceThickness = t;
						}
					}
					else if (group == 0x0020 && element == 0x0013) 
					{
						byte[] valBytes = reader.ReadBytes((int)length);
						string instStr = Encoding.ASCII.GetString(valBytes).Trim('\0', ' ');
						MetaData[tagName] = instStr;
						if (int.TryParse(instStr, out int inst))
						{
							InstanceNumber = inst;
						}
					}
					else if (group == 0x0028 && element == 0x0008)
					{
						string depthStr = Encoding.ASCII.GetString(reader.ReadBytes((int)length)).Trim('\0', ' ');
						if (!int.TryParse(depthStr, out int depth) || depth != 1)
							throw new InvalidDataException("Only single-frame DICOM images are supported.");
					}
					else if (group == 0x0028 && element == 0x0002)
					{
						samplesPerPixel = ReadAsInt(reader, length);
					}
					else if (group == 0x0028 && element == 0x0010)
					{
						Height = ReadAsInt(reader, length);
					}
					else if (group == 0x0028 && element == 0x0011)
					{
						Width = ReadAsInt(reader, length);
					}
					else if (group == 0x0028 && element == 0x0030) 
					{
						byte[] valBytes = reader.ReadBytes((int)length);
						string spacingStr = Encoding.ASCII.GetString(valBytes).Trim('\0', ' ');
						MetaData[tagName] = spacingStr;
						string[] parts = spacingStr.Split('\\');
						if (parts.Length >= 2)
						{
							if (float.TryParse(parts[0], System.Globalization.NumberStyles.Any,
								System.Globalization.CultureInfo.InvariantCulture, out float y))
							{
								PixelSpacingY = y;
							}

							if (float.TryParse(parts[1], System.Globalization.NumberStyles.Any,
								System.Globalization.CultureInfo.InvariantCulture, out float x))
							{
								PixelSpacingX = x;
							}
						}
					}
					else if (group == 0x0028 && element == 0x0100)
					{
						BitsAllocated = ReadAsInt(reader, length);
					}
					else if (group == 0x0028 && element == 0x0103)
					{
						PixelRepresentation = ReadAsInt(reader, length);
					}
					else if (group == 0x7FE0 && element == 0x0010)
					{
						MetaData[tagName] = $"[Pixel Data] {Width}x{Height}x{Depth}";
						ExtractImageData(reader, length);
						break;
					}
					else
					{
						if (length > 0 && length < 10000)
						{
							byte[] valBytes = reader.ReadBytes((int)length);
							MetaData[tagName] = ParseStringData(valBytes, tagName);
						}
						else
						{
							ms.Seek(length, SeekOrigin.Current);
							if (!MetaData.ContainsKey(tagName))
							{
								MetaData[tagName] = $"[Data Size: {length}]";
							}
						}
					}
				}
			}
			return ImageData3D != null;
		}

		/// <summary>
		/// Updates the string encoding format based on the DICOM Specific Character Set tag.
		/// </summary>
		private void UpdateEncodingFromDicomTag(string charSetStr)
		{
			if (string.IsNullOrEmpty(charSetStr)) return;

			string upper = charSetStr.ToUpper();

			try
			{
				if (upper.Contains("ISO_IR 192"))
				{
					currentEncoding = Encoding.UTF8;
				}
				else if (upper.Contains("ISO 2022 IR 87") || upper.Contains("ISO_IR 87"))
				{
					currentEncoding = Encoding.GetEncoding("iso-2022-jp");
				}
				else if (upper.Contains("ISO_IR 13") || upper.Contains("SHIFT_JIS"))
				{
					currentEncoding = Encoding.GetEncoding("shift_jis");
				}
				else if (upper.Contains("ISO_IR 100"))
				{
					currentEncoding = Encoding.GetEncoding("iso-8859-1");
				}
			}
			catch (Exception) { }
		}

		/// <summary>
		/// Parses byte arrays into strings according to the defined encoding, handling escape characters if necessary.
		/// </summary>
		private string ParseStringData(byte[] bytes, string tagName)
		{
			if (bytes == null || bytes.Length == 0) return "";

			bool hasEscape = false;
			foreach (byte b in bytes) if (b == 0x1B) hasEscape = true; 

			Encoding decodeEncoding = currentEncoding;
			if (hasEscape)
			{
				try
				{
					decodeEncoding = Encoding.GetEncoding("iso-2022-jp");
				}
				catch
				{
				}
			}

			string text = decodeEncoding.GetString(bytes).Trim('\0', ' ');
			text = text.Replace("\u001b", ""); 

			return FormatDicomString(text, tagName);
		}

		/// <summary>
		/// Formats specific DICOM strings (e.g., patient names) for better readability.
		/// </summary>
		private string FormatDicomString(string input, string tagName)
		{
			if (string.IsNullOrEmpty(input)) return input;

			input = input.Replace("\\", " / ");

			if (tagName.Contains("Name") || tagName.Contains("Physician"))
			{
				string[] groups = input.Split('=');

				for (int i = 0; i < groups.Length; i++)
				{
					groups[i] = groups[i].Replace("^", " ").Trim();
				}

				if (groups.Length == 3)
				{
					return $"{groups[1]} ({groups[0]} / {groups[2]})";
				}
				else
				{
					if (groups.Length == 2)
					{
						return $"{groups[1]} ({groups[0]})";
					}
				}

				return input.Replace("^", " ");
			}

			return input;
		}

		/// <summary>
		/// Returns a hexadecimal string representation of a DICOM Group and Element tag.
		/// </summary>
		private string GetReadableTagName(ushort group, ushort element)
		{
			return $"{group:X4},{element:X4}"; 
		}

		/// <summary>
		/// Safely reads an integer from the binary stream based on the specified byte length.
		/// </summary>
		private int ReadAsInt(BinaryReader reader, long length)
		{
			if (length == 2) return reader.ReadUInt16();
			if (length == 4) return reader.ReadInt32();
			reader.BaseStream.Seek(length, SeekOrigin.Current);

			return 0;
		}

		/// <summary>
		/// Extracts the raw pixel data from the DICOM binary stream into a 3D float array.
		/// </summary>
		private void ExtractImageData(BinaryReader reader, long length)
		{
			if (Width <= 0 || Height <= 0)
				throw new InvalidDataException("DICOM image dimensions must be positive.");

			if (MetaData.TryGetValue("0002,0010", out string transferSyntax) &&
			    transferSyntax != "1.2.840.10008.1.2" && transferSyntax != "1.2.840.10008.1.2.1")
				throw new InvalidDataException($"Unsupported DICOM transfer syntax: {transferSyntax}.");

			if (samplesPerPixel != 1 || (BitsAllocated != 8 && BitsAllocated != 16) ||
			    (PixelRepresentation != 0 && PixelRepresentation != 1) || (BitsAllocated == 8 && PixelRepresentation != 0))
				throw new InvalidDataException("Unsupported DICOM pixel format. Expected unsigned 8-bit or signed/unsigned 16-bit samples.");

			long pixelCount = checked((long)Width * Height);
			long pixelBytes = checked(pixelCount * (BitsAllocated / 8));
			long paddedBytes = pixelBytes + (pixelBytes & 1L);
			if (pixelCount > int.MaxValue || length != paddedBytes || length > reader.BaseStream.Length - reader.BaseStream.Position)
				throw new InvalidDataException("DICOM Pixel Data length does not match the declared image dimensions and format.");

			ImageData3D = new float[Width, Height, Depth];

			for (int z = 0; z < Depth; z++)
			{
				for (int y = 0; y < Height; y++)
				{
					for (int x = 0; x < Width; x++)
					{
						if (BitsAllocated == 16)
						{
							if (PixelRepresentation == 1)
							{
								ImageData3D[x, y, z] = reader.ReadInt16();
							}
							else
							{
								ImageData3D[x, y, z] = reader.ReadUInt16();
							}
						}
						else
						{
							if (BitsAllocated == 8)
							{
								ImageData3D[x, y, z] = reader.ReadByte();
							}
						}
					}
				}
			}
		}
	}

	// =========================================================================
	// Editor Extension
	// =========================================================================
#if UNITY_EDITOR
	[CustomEditor(typeof(ReadDICOM))]
	public class ReadDICOMEditor : ReadModuleTemplateEditor
	{
		SerializedProperty fallbackEncodingProp;

		/// <summary>
		/// Overrides the base class method. Initializes serialized properties specific to DICOM.
		/// </summary>
		protected override void OnEnable()
		{
			base.OnEnable();

			fallbackEncodingProp = serializedObject.FindProperty("fallbackEncoding");
		}

		/// <summary>
		/// Overrides the base class method. Appends the fallback encoding option to the data format settings UI.
		/// </summary>
		protected override void DrawDataFormatSettingsExtension()
		{
			GUILayout.Space(5f);
			EditorGUILayout.PropertyField(fallbackEncodingProp, new GUIContent("Fallback Encoding"));
			GUILayout.Space(5f);
		}

		/// <summary>
		/// Overrides the base class method to prevent rendering default custom settings at the bottom.
		/// </summary>
		protected override void DrawCustomSettingsBottom()
		{
		}
	}
#endif

	// =========================================================================
	// Main Class
	// =========================================================================
	public class ReadDICOM : ReadModuleTemplate
	{
		public string fallbackEncoding = "shift_jis";

		public List<DicomMetaEntry> metaDataList = new List<DicomMetaEntry>();

		private int requestVersion;
		private string committedSource;
		private string committedSeries;
		private string[] committedSlices;

		private struct LoadedSlice
		{
			public string path;
			public DicomData data;
		}

		protected override bool NotifyOnDataCommitOnly => true;

#if UNITY_EDITOR
		/// <summary>
		/// Resets the component to its default values and applies component reordering.
		/// </summary>
		protected override void Reset()
		{
			// Execute the base class component reordering logic.
			base.Reset();

			sourceType = DataSourceType.FOLDER; // Lock standard data source type to Folder
			dataSource = "";

			useUndefMenu      = true;
			useUndef          = true;
			undef             = 0;
			usePrecisionMenu  = false;
			useByteswapMenu   = false;
			useHeaderSkipMenu = false;
			upAxis = DataField.UpAxis.Z;
		}
#endif

		/// <summary>
		/// Overrides the base class method. Initializes module-specific settings.
		/// </summary>
		public override void InitModule()
		{
		}

		/// <summary>
		/// Overrides the base class method. The main execution function of the module that triggers the folder loading.
		/// </summary>
		public override int BodyFunc()
		{
			int version = Interlocked.Increment(ref requestVersion);
			if (string.IsNullOrEmpty(dataSource)) return 0;

			StartCoroutine(LoadFolderRoutine(dataSource, version));
			
			return 1; 
		}

		private void OnDisable()
		{
			Interlocked.Increment(ref requestVersion);
		}

		private bool IsCurrentRequest(string source, int version)
		{
			return version == requestVersion && source == dataSource;
		}

		/// <summary>
		/// Coroutine that orchestrates the directory scanning, parallel DICOM parsing, and volume construction.
		/// </summary>
		private IEnumerator LoadFolderRoutine(string source, int version)
		{
			string encoding = fallbackEncoding;
			bool hasUndef = useUndef;
			float undefValue = undef;
			DataField.UpAxis axis = upAxis;

			// Dynamically fetch all files in the target directory (supports both standard IO and Android JNI)
			List<string> files;
			try
			{
				files = GetFilesInDirectory(source);
			}
			catch (Exception ex)
			{
				Debug.LogError($"[ReadDICOM] Failed to list {source}: {ex.Message}");
				yield break;
			}

			if (files.Count == 0)
			{
				Debug.LogWarning($"[ReadDICOM] No files found in the specified directory: {source}");
				yield break;
			}

			bool useWebRequest = Application.platform == RuntimePlatform.Android || 
								 Application.platform == RuntimePlatform.WebGLPlayer || 
								 source.Contains("://");
			var slices = new LoadedSlice[files.Count];

			if (useWebRequest)
			{
				// Sequentially download and parse files via WebRequest for web and mobile architectures
				for (int i = 0; i < files.Count; i++)
				{
					string file = files[i];
					byte[] rawBytes = null;

					yield return StartCoroutine(FetchBinaryRoutine(file, (data) => { rawBytes = data; }));
					if (!IsCurrentRequest(source, version)) yield break;

					try
					{
						slices[i] = DecodeSlice(file, rawBytes, encoding);
					}
					catch (Exception ex)
					{
						Debug.LogError($"[ReadDICOM] Failed to load file ({file}): {ex.Message}");
						yield break;
					}
				}
			}
			else
			{
				// Keep the existing desktop parallel load and retain one result per input file.
				Task loadTask = Task.Run(() =>
				{
					Parallel.For(0, files.Count, (i, state) =>
					{
						if (version != Volatile.Read(ref requestVersion))
						{
							state.Stop();
							return;
						}

						string file = files[i];
						try
						{
							slices[i] = DecodeSlice(file, File.ReadAllBytes(file), encoding);
						}
						catch (Exception ex)
						{
							throw new InvalidDataException($"Failed to load file ({file}): {ex.Message}", ex);
						}
					});
				});

				yield return new WaitUntil(() => loadTask.IsCompleted);
				if (!IsCurrentRequest(source, version) || loadTask.IsCanceled) yield break;

				if (loadTask.IsFaulted)
				{
					Debug.LogError($"[ReadDICOM] {loadTask.Exception.GetBaseException().Message}");
					yield break;
				}
			}

			DataElement[] candidate;
			List<DicomMetaEntry> metadata;
			string series;
			string[] sliceIdentifiers;
			try
			{
				Array.Sort(slices, (a, b) =>
				{
					int order = a.data.InstanceNumber.CompareTo(b.data.InstanceNumber);
					return order != 0 ? order : StringComparer.Ordinal.Compare(a.path, b.path);
				});
				ValidateSlices(slices, out series, out sliceIdentifiers);
				candidate = new[] { CreateCandidate(slices, hasUndef, undefValue) };
				metadata = slices[0].data.MetaData.Select(entry => new DicomMetaEntry { Tag = entry.Key, Value = entry.Value }).ToList();
			}
			catch (Exception ex)
			{
				Debug.LogError($"[ReadDICOM] Failed to build volume: {ex.Message}");
				yield break;
			}

			Array.Clear(slices, 0, slices.Length);
			bool statsSucceeded = false;
			yield return StartCoroutine(CalcStatsForElementsRoutine(candidate, success => statsSucceeded = success));
			if (!statsSucceeded || !IsCurrentRequest(source, version)) yield break;

			CommitVolume(source, series, sliceIdentifiers, candidate, metadata, axis);
		}

		private static LoadedSlice DecodeSlice(string path, byte[] bytes, string encoding)
		{
			var data = new DicomData();
			if (!data.Parse(bytes, encoding)) throw new InvalidDataException("Missing or invalid DICOM image data.");
			return new LoadedSlice { path = path, data = data };
		}

		private static void ValidateSlices(LoadedSlice[] slices, out string series, out string[] identifiers)
		{
			series = null;
			identifiers = new string[slices.Length];
			var sopInstances = new HashSet<string>(StringComparer.Ordinal);
			var first = slices[0].data;
			for (int i = 0; i < slices.Length; i++)
			{
				var slice = slices[i].data;
				var pixels = slice.ImageData3D;
				if (slice.Width != first.Width || slice.Height != first.Height || pixels == null ||
				    pixels.GetLength(0) != slice.Width || pixels.GetLength(1) != slice.Height || pixels.GetLength(2) != 1)
					throw new InvalidDataException($"Inconsistent slice dimensions in {slices[i].path}.");

				if (slice.BitsAllocated != first.BitsAllocated || slice.PixelRepresentation != first.PixelRepresentation)
					throw new InvalidDataException($"Inconsistent pixel format in {slices[i].path}.");

				if (slice.MetaData.TryGetValue("0020,000E", out string seriesUid) && !string.IsNullOrEmpty(seriesUid))
				{
					if (series != null && series != seriesUid)
						throw new InvalidDataException($"Multiple DICOM series in the folder ({slices[i].path}).");
					series = seriesUid;
				}

				if (slice.MetaData.TryGetValue("0008,0018", out string sopUid) && !string.IsNullOrEmpty(sopUid))
				{
					if (!sopInstances.Add(sopUid))
						throw new InvalidDataException($"Duplicate DICOM image ({slices[i].path}).");
					identifiers[i] = sopUid;
				}
				else
				{
					identifiers[i] = slices[i].path;
				}
			}
		}

		private static DataElement CreateCandidate(LoadedSlice[] slices, bool hasUndef, float undefValue)
		{
			var first = slices[0].data;
			int width  = first.Width;
			int height = first.Height;
			int depth  = slices.Length;

			float spacingX = first.PixelSpacingX  > 0 ? first.PixelSpacingX  : 1.0f;
			float spacingY = first.PixelSpacingY  > 0 ? first.PixelSpacingY  : 1.0f;
			float spacingZ = first.SliceThickness > 0 ? first.SliceThickness : 1.0f;
			if (float.IsInfinity(width * spacingX) || float.IsInfinity(height * spacingY) || float.IsInfinity(depth * spacingZ))
				throw new InvalidDataException("DICOM grid extent is not finite.");

			int pointCount = checked((int)((long)width * height * depth));
			float[] volumeValues = new float[pointCount];
			int index = 0;

			for (int z = 0; z < depth; z++)
			{
				var sliceData = slices[z].data;

				for (int y = height - 1; y >= 0; y--)
				{
					for (int x = 0; x < width; x++)
					{
						volumeValues[index] = sliceData.ImageData3D[x, y, 0];
						index++;
					}
				}
			}

			List<float>[] coords = new List<float>[4];

			for (int i = 0; i < 4; i++)
			{
				coords[i] = new List<float>();
			}

			for (int i = 0; i < width; i++)
			{
				coords[0].Add(i * spacingX);
			}

			for (int j = 0; j < height; j++)
			{
				coords[1].Add(j * spacingY);
			}

			for (int k = 0; k < depth; k++)
			{
				coords[2].Add(k * spacingZ);
			}

			var element = new DataElement();
			element.SetDims(width, height, depth);
			element.SetFieldType(FieldType.RECTILINEAR);
			element.SetCoords(coords);
			if (hasUndef) element.SetUndef(undefValue);
			element.SetValues(volumeValues);
			element.SetVarName("CT_Density");
			return element;
		}

		private void CommitVolume(string source, string series, string[] sliceIdentifiers, DataElement[] candidate,
		                          List<DicomMetaEntry> metadata, DataField.UpAxis axis)
		{
			var oldElements = df.elements;
			var oldAxis = df.upAxis;
			var oldOffset = df.offset;
			bool wasLoaded = df.dataLoaded;
			var oldRotation = transform.rotation;
			var oldScale = transform.localScale;
			var childPositions = new List<(Transform child, Vector3 position)>();
			ModuleState change = ModuleState.PARAMETER_CHANGED;

			try
			{
				if (committedSlices != null && (source != committedSource || series != committedSeries ||
				    !sliceIdentifiers.SequenceEqual(committedSlices) || !SameGrid(oldElements[0], candidate[0])))
					change = ModuleState.DATAFIELD_CHANGED;

				if (centering)
				{
					foreach (Transform child in transform) childPositions.Add((child, child.localPosition));
				}

				candidate[0].SetActive(true);
				df.elements = candidate;
				df.upAxis = axis;
				PrepareLoadedData();
			}
			catch (Exception ex)
			{
				df.elements = oldElements;
				df.upAxis = oldAxis;
				df.offset = oldOffset;
				df.dataLoaded = wasLoaded;
				transform.rotation = oldRotation;
				transform.localScale = oldScale;
				foreach (var entry in childPositions)
				{
					if (entry.child != null) entry.child.localPosition = entry.position;
				}
				Debug.LogError($"[ReadDICOM] Failed to publish volume: {ex.Message}");
				return;
			}

			metaDataList = metadata;
			committedSource = source;
			committedSeries = series;
			committedSlices = sliceIdentifiers;
			SetParentChangedIntoAllChildren(change);
		}

		private static bool SameGrid(DataElement previous, DataElement candidate)
		{
			if (previous == null || !previous.dims.SequenceEqual(candidate.dims)) return false;
			for (int axis = 0; axis < 3; axis++)
			{
				if (!previous.coords[axis].SequenceEqual(candidate.coords[axis])) return false;
			}
			return true;
		}
	}
}
