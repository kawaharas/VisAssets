using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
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
		internal bool HasInstanceNumber { get; private set; }
		internal long PixelDataOffset { get; private set; }
		internal long PixelDataLength { get; private set; }
		internal int? BitsStored { get; private set; }
		internal int? HighBit { get; private set; }

		private Encoding currentEncoding;
		private int samplesPerPixel = 1;

		/// <summary>
		/// Parses the raw byte array of a DICOM file, extracting metadata and pixel data.
		/// </summary>
		public bool Parse(byte[] rawBytes, string defaultEncodingName = "shift_jis")
		{
			ImageData3D = null;
			if (rawBytes == null) return false;

			using (var stream = new MemoryStream(rawBytes, false))
			{
				if (!ParseHeader(stream, defaultEncodingName)) return false;
				using (var reader = OpenPixelReader(stream))
				{
					ImageData3D = new float[Width, Height, Depth];
					for (int y = 0; y < Height; y++)
					{
						for (int x = 0; x < Width; x++) ImageData3D[x, y, 0] = ReadPixel(reader);
					}
				}
			}
			return true;
		}

		internal bool ParseHeader(Stream stream, string defaultEncodingName)
		{
			if (stream.Length < 132) return false;
			HasInstanceNumber = false;
			InstanceNumber = 0;

			try
			{
				currentEncoding = Encoding.GetEncoding(defaultEncodingName);
			}
			catch
			{
				currentEncoding = Encoding.UTF8;
			}

			using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, true))
			{
				Stream ms = stream;
				if (!HasPart10Marker(ms)) return false;

				while (ms.Position < ms.Length)
				{
					ushort group = reader.ReadUInt16();
					ushort element = reader.ReadUInt16();
					string tagName = GetReadableTagName(group, element);

					long length = 0;
					long currentPos = ms.Position;
					string vrObj = Encoding.ASCII.GetString(reader.ReadBytes(2));
					if (vrObj.Length != 2) throw new EndOfStreamException("Incomplete DICOM tag header.");
					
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
					if (length > ms.Length - ms.Position) throw new InvalidDataException($"Invalid length for DICOM tag {tagName}.");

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
							HasInstanceNumber = true;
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
					else if (group == 0x0028 && (element == 0x0101 || element == 0x0102))
					{
						int value = ReadAsInt(reader, length);
						if (element == 0x0101) BitsStored = value;
						else HighBit = value;
						MetaData[tagName] = value.ToString();
					}
					else if (group == 0x7FE0 && element == 0x0010)
					{
						MetaData[tagName] = $"[Pixel Data] {Width}x{Height}x{Depth}";
						ValidatePixelFormat(length);
						PixelDataOffset = ms.Position;
						PixelDataLength = length;
						return true;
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
			return false;
		}

		/// <summary>
		/// Checks the marker required by this parser, leaving a matching stream at the first tag.
		/// </summary>
		internal static bool HasPart10Marker(Stream stream)
		{
			if (stream.Length < 132) return false;
			stream.Position = 128;
			return stream.ReadByte() == 'D' && stream.ReadByte() == 'I' &&
			       stream.ReadByte() == 'C' && stream.ReadByte() == 'M';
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

		private void ValidatePixelFormat(long length)
		{
			if (Width <= 0 || Height <= 0)
				throw new InvalidDataException("DICOM image dimensions must be positive.");

			if (MetaData.TryGetValue("0002,0010", out string transferSyntax) &&
			    transferSyntax != "1.2.840.10008.1.2" && transferSyntax != "1.2.840.10008.1.2.1")
				throw new InvalidDataException($"Unsupported DICOM transfer syntax: {transferSyntax}.");

			if (samplesPerPixel != 1 || (BitsAllocated != 8 && BitsAllocated != 16) ||
			    (PixelRepresentation != 0 && PixelRepresentation != 1) || (BitsAllocated == 8 && PixelRepresentation != 0))
				throw new InvalidDataException("Unsupported DICOM pixel format. Expected unsigned 8-bit or signed/unsigned 16-bit samples.");

			if (BitsStored <= 0 || BitsStored > BitsAllocated || HighBit < 0 || HighBit >= BitsAllocated ||
			    (BitsStored.HasValue && HighBit.HasValue && HighBit != BitsStored - 1))
				throw new InvalidDataException("Invalid DICOM Bits Stored or High Bit.");

			long pixelCount = checked((long)Width * Height);
			long pixelBytes = checked(pixelCount * (BitsAllocated / 8));
			long paddedBytes = pixelBytes + (pixelBytes & 1L);
			if (pixelCount > int.MaxValue || length != paddedBytes)
				throw new InvalidDataException("DICOM Pixel Data length does not match the declared image dimensions and format.");
		}

		private BinaryReader OpenPixelReader(Stream stream)
		{
			if (PixelDataLength <= 0 || PixelDataOffset > stream.Length || PixelDataLength > stream.Length - PixelDataOffset)
				throw new InvalidDataException("DICOM Pixel Data is incomplete.");

			stream.Position = PixelDataOffset;
			return new BinaryReader(stream, Encoding.UTF8, true);
		}

		private float ReadPixel(BinaryReader reader)
		{
			if (BitsAllocated == 8) return reader.ReadByte();
			if (PixelRepresentation == 1) return reader.ReadInt16();
			return reader.ReadUInt16();
		}

		internal void DecodeSlice(Stream stream, float[] destination, int offset)
		{
			using (var reader = OpenPixelReader(stream))
			{
				// The file is read forward, with each row written into its Y-flipped output position.
				for (int y = Height - 1; y >= 0; y--)
				{
					int row = offset + y * Width;
					for (int x = 0; x < Width; x++) destination[row + x] = ReadPixel(reader);
				}
			}
		}

		internal void DecodeSampledSlice(Stream stream, float[] destination, int offset, int[] xIndices, int[] yIndices)
		{
			if (xIndices.Length == Width && yIndices.Length == Height)
			{
				DecodeSlice(stream, destination, offset);
				return;
			}

			using (var reader = OpenPixelReader(stream))
			{
				long rowBytes = (long)Width * (BitsAllocated / 8);
				// Read selected source rows in file order, writing to the Y-flipped output rows.
				for (int y = yIndices.Length - 1; y >= 0; y--)
				{
					int sourceRow = Height - 1 - yIndices[y];
					stream.Position = PixelDataOffset + sourceRow * rowBytes;
					int outputRow = offset + y * xIndices.Length;
					int sourceX = 0;
					for (int x = 0; x < xIndices.Length; x++)
					{
						// Scan each selected row sequentially to avoid one seek per pixel.
						while (sourceX < xIndices[x])
						{
							ReadPixel(reader);
							sourceX++;
						}
						destination[outputRow + x] = ReadPixel(reader);
						sourceX++;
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
		SerializedProperty xSamplingStepProp;
		SerializedProperty ySamplingStepProp;
		SerializedProperty zSamplingStepProp;
		private double nextStatusRefresh;
		private int displayedStatusRevision;

		/// <summary>
		/// Overrides the base class method. Initializes serialized properties specific to DICOM.
		/// </summary>
		protected override void OnEnable()
		{
			base.OnEnable();

			fallbackEncodingProp = serializedObject.FindProperty("fallbackEncoding");
			xSamplingStepProp = serializedObject.FindProperty("xSamplingStep");
			ySamplingStepProp = serializedObject.FindProperty("ySamplingStep");
			zSamplingStepProp = serializedObject.FindProperty("zSamplingStep");
			EditorApplication.update += RefreshLoadStatus;
		}

		private void OnDisable()
		{
			EditorApplication.update -= RefreshLoadStatus;
		}

		private void RefreshLoadStatus()
		{
			if (!Application.isPlaying || EditorApplication.timeSinceStartup < nextStatusRefresh) return;
			nextStatusRefresh = EditorApplication.timeSinceStartup + 0.2;
			if (target is ReadDICOM reader && reader != null && displayedStatusRevision != reader.LoadStatusRevision)
				Repaint();
		}

		public override void OnInspectorGUI()
		{
			var reader = (ReadDICOM)target;
			Vector3Int previousSteps = reader.SamplingSteps;
			base.OnInspectorGUI();
			if (Application.isPlaying && !previousSteps.Equals(reader.SamplingSteps)) reader.InvalidateLoadRequest();
		}

		/// <summary>
		/// Overrides the base class method. Appends the fallback encoding option to the data format settings UI.
		/// </summary>
		protected override void DrawDataFormatSettingsExtension()
		{
			GUILayout.Space(5f);
			EditorGUILayout.PropertyField(fallbackEncodingProp, new GUIContent("Fallback Encoding"));
			GUILayout.Space(5f);
			EditorGUILayout.LabelField("Sampling", EditorStyles.boldLabel);
			DrawSamplingStep(xSamplingStepProp, "X Sampling Step");
			DrawSamplingStep(ySamplingStepProp, "Y Sampling Step");
			DrawSamplingStep(zSamplingStepProp, "Z Sampling Step");
			GUILayout.Space(5f);
		}

		private static void DrawSamplingStep(SerializedProperty step, string label)
		{
			EditorGUILayout.PropertyField(step, new GUIContent(label));
			if (step.intValue < 1) step.intValue = 1;
		}

		/// <summary>
		/// Displays runtime load information without editing the serialized settings.
		/// </summary>
		protected override void DrawCustomSettingsBottom()
		{
			var reader = (ReadDICOM)target;
			displayedStatusRevision = reader.LoadStatusRevision;
			var state = Application.isPlaying ? reader.CurrentLoadState : ReadDICOM.LoadState.Idle;
			string label;
			switch (state)
			{
				case ReadDICOM.LoadState.ReadingHeaders: label = "Reading Headers"; break;
				case ReadDICOM.LoadState.LoadingSlices: label = "Loading Slices"; break;
				case ReadDICOM.LoadState.ComputingStatistics: label = "Computing Statistics"; break;
				default: label = state.ToString(); break;
			}

			EditorGUILayout.Space();
			EditorGUILayout.LabelField("Load Status", EditorStyles.boldLabel);
			EditorGUILayout.LabelField("State", label);
			if (state == ReadDICOM.LoadState.Idle) return;

			Vector3Int steps = reader.LoadSamplingSteps;
			EditorGUILayout.LabelField("Sampling Step (X/Y/Z)", $"{steps.x} / {steps.y} / {steps.z}");
			if (reader.LoadHeadersCheckedCount > 0 && state != ReadDICOM.LoadState.ReadingHeaders)
			{
				EditorGUILayout.LabelField("Files Checked", $"{reader.LoadHeadersCheckedCount} / {reader.LoadHeaderCandidateCount}");
				EditorGUILayout.LabelField("DICOM Images / Excluded", $"{reader.LoadDicomImageCount} / {reader.LoadExcludedFileCount}");
			}
			if (reader.LoadProgress is float progress)
			{
				string units = state == ReadDICOM.LoadState.ReadingHeaders ? "files checked" : "slices";
				EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(), progress,
					$"{reader.LoadProcessedCount} / {reader.LoadTotalCount} {units}");
			}
			if (state == ReadDICOM.LoadState.Failed)
				EditorGUILayout.HelpBox(reader.LoadError, MessageType.Error);
		}
	}
#endif

	// =========================================================================
	// Main Class
	// =========================================================================
	public class ReadDICOM : ReadModuleTemplate
	{
		public enum LoadState
		{
			Idle,
			ReadingHeaders,
			Preparing,
			LoadingSlices,
			ComputingStatistics,
			Completed,
			Failed,
			Cancelled
		}

		// Read these runtime properties on the Unity main thread.
		public LoadState CurrentLoadState { get; private set; }
		public int LoadRequestId { get; private set; }
		public Vector3Int LoadSamplingSteps { get; private set; }
		public int LoadHeaderCandidateCount { get; private set; }
		public int LoadHeadersCheckedCount { get; private set; }
		public int LoadDicomImageCount { get; private set; }
		public int LoadExcludedFileCount => LoadHeadersCheckedCount - LoadDicomImageCount;
		public int LoadProcessedCount { get; private set; }
		public int LoadTotalCount { get; private set; }
		public float? LoadProgress => LoadTotalCount > 0 ? (float?)LoadProcessedCount / LoadTotalCount : null;
		public string LoadError { get; private set; }
		internal int LoadStatusRevision { get; private set; }

		public string fallbackEncoding = "shift_jis";

		public List<DicomMetaEntry> metaDataList = new List<DicomMetaEntry>();

		private const long MiB = 1L << 20;
		private const long MaxContiguousValueBytes = 512 * MiB;
		private const long MaxAndroidVolumeBytes = 2048 * MiB;
		private const long UnknownMemoryBudgetBytes = 1024 * MiB;

		// Allows both storage paths to be exercised without adding an Inspector option.
		internal long ContiguousValueLimitBytes { get; set; } = MaxContiguousValueBytes;

		[SerializeField] private int xSamplingStep = 1;
		[SerializeField] private int ySamplingStep = 1;
		[SerializeField] private int zSamplingStep = 1;
		private Vector3Int committedSamplingSteps = new Vector3Int(1, 1, 1);

		internal int XSamplingStep
		{
			get => Math.Max(1, xSamplingStep);
			set => SetSamplingStep(ref xSamplingStep, value);
		}

		internal int YSamplingStep
		{
			get => Math.Max(1, ySamplingStep);
			set => SetSamplingStep(ref ySamplingStep, value);
		}

		internal int ZSamplingStep
		{
			get => Math.Max(1, zSamplingStep);
			set => SetSamplingStep(ref zSamplingStep, value);
		}

		internal int CommittedXSamplingStep => committedSamplingSteps.x;
		internal int CommittedYSamplingStep => committedSamplingSteps.y;
		internal int CommittedZSamplingStep => committedSamplingSteps.z;
		internal Vector3Int SamplingSteps => new Vector3Int(XSamplingStep, YSamplingStep, ZSamplingStep);

		private void SetSamplingStep(ref int step, int value)
		{
			if (value < 1) throw new ArgumentOutOfRangeException(nameof(value), "Sampling step must be at least 1.");
			if (step == value) return;
			step = value;
			InvalidateLoadRequest();
		}

		private int requestVersion;
		private string committedSource;
		private string committedSeries;
		private string[] committedSlices;

		private struct LoadedSlice
		{
			public string path;
			public DicomData data;
			public long fileLength;
			public DateTime lastWriteTime;
			public byte[] contentHash;
		}

		private sealed class VolumeValues
		{
			private readonly int pointCount;
			private readonly int sliceSize;
			private readonly float[] buffer;
			private readonly LargeFloatArray.Builder builder;
			private int written;

			internal VolumeValues(int pointCount, int sliceSize, bool segmented)
			{
				this.pointCount = pointCount;
				this.sliceSize = sliceSize;
				buffer = new float[segmented ? sliceSize : pointCount];
				if (segmented) builder = new LargeFloatArray.Builder(pointCount);
			}

			internal void AppendSlice(DicomData slice, Stream stream, int[] xIndices, int[] yIndices)
			{
				if (written > pointCount - sliceSize)
					throw new InvalidDataException("Too many DICOM values for the declared volume.");

				slice.DecodeSampledSlice(stream, buffer, builder == null ? written : 0, xIndices, yIndices);
				if (builder != null) builder.Append(buffer);
				written += sliceSize;
			}

			internal void SetValues(DataElement element)
			{
				if (written != pointCount)
					throw new InvalidDataException($"Expected {pointCount} DICOM values but decoded {written}.");

				if (builder == null) element.AdoptValues(buffer);
				else element.SetLargeValues(builder.Build());
			}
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
			XSamplingStep = YSamplingStep = ZSamplingStep = 1;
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
			Vector3Int steps = SamplingSteps;
			int version = Interlocked.Increment(ref requestVersion);
			LoadRequestId = version;
			LoadSamplingSteps = steps;
			LoadHeaderCandidateCount = 0;
			LoadHeadersCheckedCount = 0;
			LoadDicomImageCount = 0;
			SetLoadStatus(LoadState.ReadingHeaders);
			string source = dataSource;
			if (string.IsNullOrEmpty(source))
			{
				FailLoad("No DICOM folder was specified.");
				return 0;
			}

			StartCoroutine(TrackLoadRoutine(LoadFolderRoutine(source, version, steps), source, version, steps));
			
			return 1; 
		}

		private void OnDisable()
		{
			InvalidateLoadRequest();
		}

		internal void InvalidateLoadRequest()
		{
			Interlocked.Increment(ref requestVersion);
			if (IsLoading) SetLoadStatus(LoadState.Cancelled);
		}

		private bool IsLoading => CurrentLoadState == LoadState.ReadingHeaders ||
		                          CurrentLoadState == LoadState.Preparing ||
		                          CurrentLoadState == LoadState.LoadingSlices ||
		                          CurrentLoadState == LoadState.ComputingStatistics;

		private bool CheckLoadRequest(string source, int version, Vector3Int steps)
		{
			if (version != requestVersion || !IsLoading) return false;
			if (source == dataSource && steps.Equals(SamplingSteps)) return true;
			InvalidateLoadRequest();
			return false;
		}

		private void SetLoadStatus(LoadState state, int total = 0, string error = null)
		{
			CurrentLoadState = state;
			LoadProcessedCount = 0;
			LoadTotalCount = total;
			LoadError = error;
			LoadStatusRevision++;
		}

		private void ReportLoadedItems(int count)
		{
			if (count == LoadProcessedCount) return;
			LoadProcessedCount = count;
			LoadStatusRevision++;
		}

		private void FailLoad(string reason)
		{
			SetLoadStatus(LoadState.Failed, error: reason);
			Debug.LogError($"[ReadDICOM] {reason}");
		}

		// Observe unexpected exceptions from the load and its nested coroutines on the main thread.
		private IEnumerator TrackLoadRoutine(IEnumerator routine, string source, int version, Vector3Int steps)
		{
			using (routine as IDisposable)
			{
				while (CheckLoadRequest(source, version, steps))
				{
					object instruction;
					try
					{
						if (!routine.MoveNext()) yield break;
						instruction = routine.Current;
					}
					catch (Exception ex)
					{
						if (CheckLoadRequest(source, version, steps)) FailLoad(ex.Message);
						yield break;
					}
					yield return instruction;
				}
			}
		}

		/// <summary>
		/// Reads and sorts headers before decoding one slice at a time into the candidate volume.
		/// </summary>
		private IEnumerator LoadFolderRoutine(string source, int version, Vector3Int steps)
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
				FailLoad($"Failed to list {source}: {ex.Message}");
				yield break;
			}

			LoadHeaderCandidateCount = files.Count;
			if (files.Count == 0)
			{
				FailLoad($"No DICOM images found in the specified directory: {source}");
				yield break;
			}

			bool useWebRequest = Application.platform == RuntimePlatform.Android || 
								 Application.platform == RuntimePlatform.WebGLPlayer || 
								 source.Contains("://");
			var slices = new LoadedSlice[files.Count];
			int imageCount = 0;
			SetLoadStatus(LoadState.ReadingHeaders, files.Count);

			if (useWebRequest)
			{
				// The existing fetch API returns a whole file. Keep only the header and fingerprint.
				for (int i = 0; i < files.Count; i++)
				{
					string file = files[i];
					byte[] rawBytes = null;

					yield return StartCoroutine(TrackLoadRoutine(FetchBinaryRoutine(file, data => rawBytes = data), source, version, steps));
					if (!CheckLoadRequest(source, version, steps)) yield break;

					try
					{
						if (rawBytes == null) throw new InvalidDataException("Missing DICOM data.");
						using (var stream = new MemoryStream(rawBytes, false))
						{
							if (TryReadHeader(file, stream, encoding, out var slice))
							{
								using (var hash = SHA256.Create()) slice.contentHash = hash.ComputeHash(rawBytes);
								slices[imageCount++] = slice;
							}
						}
					}
					catch (Exception ex)
					{
						FailLoad($"Failed to load file ({file}): {ex.Message}");
						yield break;
					}
					LoadHeadersCheckedCount = i + 1;
					LoadDicomImageCount = imageCount;
					ReportLoadedItems(i + 1);
				}
			}
			else
			{
				// Seekable desktop files only need to be read up to the start of Pixel Data.
				int headersRead = 0;
				Task loadTask = Task.Run(() =>
				{
					for (int i = 0; i < files.Count; i++)
					{
						if (version != Volatile.Read(ref requestVersion))
						{
							return;
						}

						string file = files[i];
						try
						{
							DateTime stamp = File.GetLastWriteTimeUtc(file);
							using (var stream = File.OpenRead(file))
							{
								if (TryReadHeader(file, stream, encoding, out var slice))
								{
									slice.lastWriteTime = stamp;
									ValidateFileStamp(slice, stream);
									slices[imageCount++] = slice;
								}
							}
						Volatile.Write(ref headersRead, i + 1);
						}
						catch (Exception ex)
						{
							throw new InvalidDataException($"Failed to load file ({file}): {ex.Message}", ex);
						}
					}
				});

				yield return WaitForLoadTask(loadTask, () => Volatile.Read(ref headersRead), source, version, steps);
				if (!CheckLoadRequest(source, version, steps)) yield break;
				LoadHeadersCheckedCount = headersRead;
				LoadDicomImageCount = imageCount;
				if (loadTask.IsCanceled)
				{
					InvalidateLoadRequest();
					yield break;
				}

				if (loadTask.IsFaulted)
				{
					FailLoad(loadTask.Exception.GetBaseException().Message);
					yield break;
				}
			}

			if (LoadExcludedFileCount > 0)
				Debug.Log($"[ReadDICOM] Excluded {LoadExcludedFileCount} non-DICOM document(s); found {imageCount} DICOM image(s).");
			if (imageCount == 0)
			{
				FailLoad($"No DICOM images found in {source} after checking {files.Count} file(s).");
				yield break;
			}
			if (imageCount != slices.Length) Array.Resize(ref slices, imageCount);

			SetLoadStatus(LoadState.Preparing);
			yield return null;

			VolumeValues volumeValues;
			int[] xIndices, yIndices;
			int[] sliceIndices;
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
				xIndices = GetSampledIndices(slices[0].data.Width, steps.x);
				yIndices = GetSampledIndices(slices[0].data.Height, steps.y);
				sliceIndices = GetSampledIndices(slices.Length, steps.z);
				volumeValues = AllocateVolumeValues(slices, sliceIndices, xIndices.Length, yIndices.Length, useWebRequest);
			}
			catch (Exception ex)
			{
				FailLoad($"Failed to prepare volume: {ex.Message}");
				yield break;
			}

			SetLoadStatus(LoadState.LoadingSlices, sliceIndices.Length);
			int slicesLoaded = 0;
			if (useWebRequest)
			{
				foreach (int sliceIndex in sliceIndices)
				{
					var slice = slices[sliceIndex];
					byte[] rawBytes = null;
					yield return StartCoroutine(TrackLoadRoutine(FetchBinaryRoutine(slice.path, data => rawBytes = data), source, version, steps));
					if (!CheckLoadRequest(source, version, steps)) yield break;

					try
					{
						using (var hash = SHA256.Create())
						{
							if (rawBytes == null || rawBytes.LongLength != slice.fileLength ||
							    !hash.ComputeHash(rawBytes).SequenceEqual(slice.contentHash))
								throw new InvalidDataException("DICOM file changed between header and pixel reads.");
						}
						using (var stream = new MemoryStream(rawBytes, false))
							volumeValues.AppendSlice(slice.data, stream, xIndices, yIndices);
					}
					catch (Exception ex)
					{
						FailLoad($"Failed to decode ({slice.path}): {ex.Message}");
						yield break;
					}
					ReportLoadedItems(++slicesLoaded);
				}
			}
			else
			{
				Task decodeTask = Task.Run(() =>
				{
					foreach (int sliceIndex in sliceIndices)
					{
						if (version != Volatile.Read(ref requestVersion)) return;

						var slice = slices[sliceIndex];
						using (var stream = File.OpenRead(slice.path))
						{
							ValidateFileStamp(slice, stream);
							volumeValues.AppendSlice(slice.data, stream, xIndices, yIndices);
							ValidateFileStamp(slice, stream);
						}
						Volatile.Write(ref slicesLoaded, slicesLoaded + 1);
					}
				});
				yield return WaitForLoadTask(decodeTask, () => Volatile.Read(ref slicesLoaded), source, version, steps);
				if (!CheckLoadRequest(source, version, steps)) yield break;
				if (decodeTask.IsCanceled)
				{
					InvalidateLoadRequest();
					yield break;
				}
				if (decodeTask.IsFaulted)
				{
					FailLoad($"Failed to decode volume: {decodeTask.Exception.GetBaseException().Message}");
					yield break;
				}
			}

			DataElement[] candidate;
			List<DicomMetaEntry> metadata;
			try
			{
				var first = slices[sliceIndices[0]].data;
				candidate = new[] { CreateCandidate(first, xIndices, yIndices, sliceIndices, volumeValues, hasUndef, undefValue) };
				metadata = first.MetaData.Select(entry => new DicomMetaEntry { Tag = entry.Key, Value = entry.Value }).ToList();
			}
			catch (Exception ex)
			{
				FailLoad($"Failed to build volume: {ex.Message}");
				yield break;
			}

			volumeValues = null;
			SetLoadStatus(LoadState.ComputingStatistics);
			bool statsSucceeded = false;
			yield return StartCoroutine(TrackLoadRoutine(CalcStatsForElementsRoutine(candidate, success => statsSucceeded = success),
				source, version, steps));
			if (!CheckLoadRequest(source, version, steps)) yield break;
			if (!statsSucceeded)
			{
				FailLoad("Statistics calculation failed. See the Console for details.");
				yield break;
			}

			if (CommitVolume(source, series, sliceIdentifiers, candidate, metadata, axis, steps) &&
			    CheckLoadRequest(source, version, steps))
				SetLoadStatus(LoadState.Completed);
		}

		private WaitUntil WaitForLoadTask(Task task, Func<int> getCount, string source, int version, Vector3Int steps)
		{
			return new WaitUntil(() =>
			{
				bool completed = task.IsCompleted;
				if (CheckLoadRequest(source, version, steps)) ReportLoadedItems(getCount());
				return completed;
			});
		}

		private static int[] GetSampledIndices(int length, int step)
		{
			int last = length - 1;
			int regularCount = 1 + last / step;
			int outputLength = last % step == 0 ? regularCount : regularCount + 1;
			var indices = new int[outputLength];
			for (int z = 0; z < regularCount; z++) indices[z] = z * step;
			indices[outputLength - 1] = last;
			return indices;
		}

		private VolumeValues AllocateVolumeValues(LoadedSlice[] slices, int[] sliceIndices, int width, int height, bool useWebRequest)
		{
			long sliceSize = checked((long)width * height);
			long pointCount = checked(sliceSize * sliceIndices.Length);
			if (pointCount <= 0 || pointCount > int.MaxValue)
				throw new InvalidDataException($"DICOM volume has {pointCount} points, outside the supported Int32 range.");

			long budget = GetVolumeBudgetBytes(Application.platform == RuntimePlatform.Android, SystemInfo.systemMemorySize);
			long contiguousLimit = Math.Min(Math.Min(ContiguousValueLimitBytes, MaxContiguousValueBytes), budget / 2);
			long valueBytes = checked(pointCount * sizeof(float));
			bool segmented = valueBytes > contiguousLimit;
			long sliceBytes = checked(sliceSize * sizeof(float));
			if (segmented && sliceBytes > MaxContiguousValueBytes)
				throw new InvalidDataException($"DICOM slice requires a contiguous {sliceBytes / MiB} MiB decode buffer.");

			long chunkCount = checked((pointCount + LargeFloatArray.ChunkLength - 1L) / LargeFloatArray.ChunkLength);
			// Allow for chunk headers and references, and for the fetched native/managed file copies.
			long scratchBytes = segmented ? checked(sliceBytes + chunkCount * (32L + IntPtr.Size)) : 0;
			if (useWebRequest) scratchBytes = checked(scratchBytes + 2L * sliceIndices.Max(index => slices[index].fileLength));

			long publishedBytes = 0;
			if (df.elements != null)
			{
				foreach (var element in df.elements)
					publishedBytes = checked(publishedBytes + (long)(element?.ValueCount ?? 0) * sizeof(float));
			}

			long requiredBytes = checked(publishedBytes + valueBytes + scratchBytes);
			if (requiredBytes > budget)
				throw new InvalidDataException($"DICOM load needs about {requiredBytes / (double)MiB:F1} MiB including the previous volume; the reader budget is {budget / MiB} MiB.");

			return new VolumeValues((int)pointCount, (int)sliceSize, segmented);
		}

		private static long GetVolumeBudgetBytes(bool android, int reportedMemoryMiB)
		{
			if (reportedMemoryMiB <= 0) return UnknownMemoryBudgetBytes;

			long memory = checked(reportedMemoryMiB * MiB);
			// Leave headroom for Unity, the OS and downstream rendering allocations.
			return android ? Math.Min(MaxAndroidVolumeBytes, memory / 3) : memory - memory / 4;
		}

		private static bool TryReadHeader(string path, Stream stream, string encoding, out LoadedSlice slice)
		{
			slice = default;
			if (IsNonDicomDocument(path, stream)) return false;

			var data = new DicomData();
			long length = stream.Length;
			if (!data.ParseHeader(stream, encoding)) throw new InvalidDataException("Missing or invalid DICOM image data.");
			slice = new LoadedSlice { path = path, data = data, fileLength = length };
			return true;
		}

		private static bool IsNonDicomDocument(string path, Stream stream)
		{
			string extension = Path.GetExtension(path);
			if (!string.Equals(extension, ".txt", StringComparison.OrdinalIgnoreCase) &&
			    !string.Equals(extension, ".md", StringComparison.OrdinalIgnoreCase) &&
			    !string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase)) return false;
			if (DicomData.HasPart10Marker(stream)) return false;

			// Exclude only known text sidecars. Binary-looking or ambiguous files still go through validation.
			stream.Position = 0;
			int prefixLength = (int)Math.Min(stream.Length, 512);
			for (int i = 0; i < prefixLength; i++)
			{
				int value = stream.ReadByte();
				if (value < 0 || value == 127 || (value < 32 && value != '\t' && value != '\r' && value != '\n'))
					return false;
			}
			return true;
		}

		private static void ValidateFileStamp(LoadedSlice slice, Stream stream)
		{
			if (stream.Length != slice.fileLength || File.GetLastWriteTimeUtc(slice.path) != slice.lastWriteTime)
				throw new InvalidDataException($"DICOM file changed during loading ({slice.path}).");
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
				if (slices.Length > 1 && !slice.HasInstanceNumber)
					throw new InvalidDataException($"Missing or invalid Instance Number in {slices[i].path}.");
				if (i > 0 && slice.InstanceNumber == slices[i - 1].data.InstanceNumber)
					throw new InvalidDataException($"Duplicate Instance Number {slice.InstanceNumber} in {slices[i].path}.");

				if (slice.Width != first.Width || slice.Height != first.Height || slice.Depth != first.Depth)
					throw new InvalidDataException($"Inconsistent slice dimensions in {slices[i].path}.");

				if (slice.BitsAllocated != first.BitsAllocated || slice.PixelRepresentation != first.PixelRepresentation ||
				    slice.BitsStored != first.BitsStored || slice.HighBit != first.HighBit)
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

		private static DataElement CreateCandidate(DicomData first, int[] xIndices, int[] yIndices, int[] sliceIndices,
		                                           VolumeValues volumeValues, bool hasUndef, float undefValue)
		{
			int width  = xIndices.Length;
			int height = yIndices.Length;
			int depth  = sliceIndices.Length;

			float spacingX = first.PixelSpacingX  > 0 ? first.PixelSpacingX  : 1.0f;
			float spacingY = first.PixelSpacingY  > 0 ? first.PixelSpacingY  : 1.0f;
			float spacingZ = first.SliceThickness > 0 ? first.SliceThickness : 1.0f;
			long zExtent = (long)sliceIndices[depth - 1] + 1;
			if (float.IsInfinity(first.Width * spacingX) || float.IsInfinity(first.Height * spacingY) || float.IsInfinity(zExtent * spacingZ))
				throw new InvalidDataException("DICOM grid extent is not finite.");

			List<float>[] coords = new List<float>[4];

			for (int i = 0; i < 4; i++)
			{
				coords[i] = new List<float>();
			}

			for (int i = 0; i < width; i++)
			{
				coords[0].Add(xIndices[i] * spacingX);
			}

			for (int j = 0; j < height; j++)
			{
				coords[1].Add(yIndices[j] * spacingY);
			}

			for (int k = 0; k < depth; k++)
			{
				coords[2].Add(sliceIndices[k] * spacingZ);
			}

			var element = new DataElement();
			element.SetDims(width, height, depth);
			element.SetFieldType(FieldType.RECTILINEAR);
			element.SetCoords(coords);
			if (hasUndef) element.SetUndef(undefValue);
			volumeValues.SetValues(element);
			element.SetVarName("CT_Density");
			return element;
		}

		private bool CommitVolume(string source, string series, string[] sliceIdentifiers, DataElement[] candidate,
		                          List<DicomMetaEntry> metadata, DataField.UpAxis axis, Vector3Int steps)
		{
			var oldElements = df.elements;
			var oldAxis = df.upAxis;
			var oldOffset = df.offset;
			bool wasLoaded = df.dataLoaded;
			bool applyPlacement = committedSlices == null;
			var oldRotation = transform.rotation;
			var oldScale = transform.localScale;
			List<(Transform child, Vector3 position)> childPositions = null;
			ModuleState change = ModuleState.PARAMETER_CHANGED;

			try
			{
				if (!applyPlacement && (!committedSamplingSteps.Equals(steps) || source != committedSource || series != committedSeries ||
				    !sliceIdentifiers.SequenceEqual(committedSlices) || !SameGrid(oldElements[0], candidate[0])))
					change = ModuleState.DATAFIELD_CHANGED;

				if (applyPlacement && centering)
				{
					childPositions = new List<(Transform child, Vector3 position)>();
					foreach (Transform child in transform) childPositions.Add((child, child.localPosition));
				}

				candidate[0].SetActive(true);
				df.elements = candidate;
				df.upAxis = axis;
				PrepareLoadedData(applyPlacement);
			}
			catch (Exception ex)
			{
				df.elements = oldElements;
				df.upAxis = oldAxis;
				df.offset = oldOffset;
				df.dataLoaded = wasLoaded;
				if (applyPlacement)
				{
					transform.rotation = oldRotation;
					transform.localScale = oldScale;
					if (childPositions != null)
					{
						foreach (var entry in childPositions)
						{
							if (entry.child != null) entry.child.localPosition = entry.position;
						}
					}
				}
				FailLoad($"Failed to publish volume: {ex.Message}");
				return false;
			}

			metaDataList = metadata;
			committedSource = source;
			committedSeries = series;
			committedSlices = sliceIdentifiers;
			committedSamplingSteps = steps;
			SetParentChangedIntoAllChildren(change);
			return true;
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
