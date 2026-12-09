using System.Collections;
using UnityEngine;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace VisAssets.SciVis.Structured.ExtractVector
{
	// =========================================================================
	// Editor Extension
	// =========================================================================
#if UNITY_EDITOR
	[CustomEditor(typeof(ExtractVector))]
	public class ExtractVectorEditor : Editor
	{
		public override void OnInspectorGUI()
		{
			var extractVector = target as ExtractVector;

			if (extractVector == null) return;

			if (extractVector.channels == null || extractVector.channels.Length < 3)
			{
				extractVector.channels = new int[3] { 0, 0, 0 };
			}

			if (extractVector.channelStates == null || extractVector.channelStates.Length < 3)
			{
				extractVector.channelStates = new bool[3] { false, false, false };
			}

			serializedObject.Update();

			EditorGUI.BeginChangeCheck();

			EditorStyles.popup.fontSize = 11;
			EditorStyles.popup.fixedHeight = 18f;
//			EditorStyles.popup.margin = new RectOffset(0, 0, 5, 5);
			EditorStyles.label.fontSize = 11;
			EditorStyles.label.fixedHeight = 18f;

			GUILayout.Space(10f);

			string[] displayedNames = (extractVector.varNames != null && extractVector.varNames.Length > 0)
				? extractVector.varNames
				: new string[] { "No Data Loaded" };

			bool[] newStates   = new bool[3];
			int[]  newChannels = new int[3];

			for (int i = 0; i < 3; ++i)
			{
				EditorGUILayout.BeginHorizontal();

				// Toggle
				newStates[i] = EditorGUILayout.ToggleLeft($"Channel {i}", extractVector.channelStates[i], GUILayout.Width(80f));

				EditorGUI.BeginDisabledGroup(!newStates[i]);

				// Dropdown
				int currentIdx;
				if (extractVector.varNames != null && extractVector.varNames.Length > 0)
				{
					currentIdx = Mathf.Clamp(extractVector.channels[i], 0, extractVector.varNames.Length - 1);
				}
				else
				{
					currentIdx = 0;
				}

				int selectedIdx = EditorGUILayout.Popup("", currentIdx, displayedNames);

				newChannels[i] = extractVector.channels[i];

				if (extractVector.varNames != null && extractVector.varNames.Length > 0)
				{
					if (selectedIdx != currentIdx)
					{
						newChannels[i] = selectedIdx;
					}
				}

				// IntField (Direct Input)
				newChannels[i] = EditorGUILayout.IntField(newChannels[i], GUILayout.Width(40f));
				newChannels[i] = Mathf.Max(0, newChannels[i]);

				EditorGUI.EndDisabledGroup();

				EditorGUILayout.EndHorizontal();

				GUILayout.Space(10f);
			}

			EditorGUILayout.HelpBox("Grid dimensions and coordinate topologies must match across all input elements.", MessageType.Info);

			GUILayout.Space(10f);

			EditorGUILayout.PropertyField(serializedObject.FindProperty("UIPrefab"), new GUIContent("UI Prefab"));

			GUILayout.Space(5f);

			if (EditorGUI.EndChangeCheck())
			{
				Undo.RecordObject(target, "ExtractVector");

				for (int i = 0; i < 3; i++)
				{
					extractVector.SetChannel(i, newChannels[i]);
					extractVector.SetActive(i, newStates[i]);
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
	[DisallowMultipleComponent]
	public class ExtractVector : FilterModuleTemplate
	{
		[SerializeField]
		public bool[] channelStates = new bool[3] { false, false, false };

		[SerializeField]
		public int[]  channels      = new int[3] { 0, 0, 0 };

		[ReadOnly]
		public string[] varNames = { };

		[SerializeField]
		private int activeChannelNum;

#if UNITY_EDITOR
		protected override void Reset()
		{
			base.Reset();

			channelStates = new bool[3] { false, false, false };
			channels      = new int[3] { 0, 0, 0 };
		}
#endif

		public override void InitModule()
		{
			activeChannelNum = 0;

			// Ensure arrays are perfectly initialized to a length of 3 at runtime,
			// without relying on the Editor Inspector being active.
			if (channelStates == null || channelStates.Length < 3) channelStates = new bool[3] { false, false, false };
			if (channels == null || channels.Length < 3) channels = new int[3] { 0, 0, 0 };

			df.CreateElements(3);
		}

		public override int BodyFunc()
		{
			if (pdf == null) return 0;

			CheckActiveElements(pdf.elements);
			for (int i = 0; i < 3; i++)
			{
				if (activeChannelNum > 0 && channelStates[i])
				{
					var element = pdf.elements[channels[i]].Clone();
					element.SetActive(true);
					df.elements[i] = element;
				}
				else
				{
					df.elements[i] = new DataElement();
				}
			}
			df.coordinateSystem = pdf.coordinateSystem;
			df.upAxis = pdf.upAxis;
			df.scale  = pdf.scale;
			df.offset = pdf.offset;

			return 1;
		}

		protected override void OnDataFieldChanged()
		{
			System.Array.Clear(channels, 0, channels.Length);
			System.Array.Clear(channelStates, 0, channelStates.Length);
		}

		public override void ReSetParameters()
		{
			int varNum = pdf?.elements?.Length ?? 0;
			varNames = new string[varNum];

			for (int i = 0; i < varNum; i++)
			{
				var varName = pdf.elements[i]?.varName;

				if (!string.IsNullOrEmpty(varName))
				{
					varNames[i] = varName;
				}
				else
				{
					varNames[i] = $"variable {i}";
				}
			}
		}

		public override void SetParameters()
		{
			if (!IsParentChange(activation.GetParentChanged())) ResetUICore();
		}

		public override void ResetUI()
		{
			if (UIPanel == null) return;

			int varNum = pdf?.elements?.Length ?? 0;
			for (int n = 0; n < 3; n++)
			{
				char axis = (char)('U' + n);
				var toggleObj   = UIPanel.transform.Find($"Channels/Toggle {axis}");
				var dropdownObj = UIPanel.transform.Find($"Channel{n}/Dropdown");

				if (toggleObj == null || dropdownObj == null) continue;

				var toggle   = toggleObj.GetComponent<Toggle>();
				var dropdown = dropdownObj.GetComponent<Dropdown>();

				dropdown.ClearOptions();

				for (int i = 0; i < varNum; i++)
				{
					var varName = pdf.elements[i]?.varName;

					if (!string.IsNullOrEmpty(varName))
					{
						dropdown.options.Add(new Dropdown.OptionData { text = varName });
					}
					else
					{
						dropdown.options.Add(new Dropdown.OptionData { text = $"variable #{i}" });
					}
				}

				toggle.SetIsOnWithoutNotify(channelStates[n]);
				toggle.interactable = varNum > 0;
				dropdown.SetValueWithoutNotify(channels[n]);
				dropdown.interactable = varNum > 0 && channelStates[n];
				dropdown.RefreshShownValue();
			}
		}

		public void SetChannel(int channel_id, int element_id)
		{
			channels[channel_id] = Mathf.Max(0, element_id);

			if (IsDataLoadedToParent()) ParameterChanged();
		}

		public void SetActive(int channel_id, bool state)
		{
			channelStates[channel_id] = state;

			if (IsDataLoadedToParent()) ParameterChanged();
		}

		/// <summary>
		/// Validates if all selected elements share the exact same dimensions and undefined value settings.
		/// If validation fails, downstream modules will not receive active vector data.
		/// </summary>
		private void CheckActiveElements(DataElement[] parentElements)
		{
			activeChannelNum = 0;
			if (parentElements == null) return;

			DataElement first = null;
			int count = 0;
			for (int i = 0; i < 3; i++)
			{
				if (!channelStates[i]) continue;

				int channel = channels[i];
				if ((uint)channel >= (uint)parentElements.Length) return;

				var element = parentElements[channel];
				if (element == null || !element.isActive || element.dims == null || element.dims.Length < 3) return;

				if (first == null)
				{
					first = element;
				}
				else
				{
					for (int axis = 0; axis < 3; axis++)
					{
						if (element.dims[axis] != first.dims[axis]) return;
					}

					if (element.useUndef != first.useUndef || (first.useUndef && element.undef != first.undef)) return;
				}

				count++;
			}

			activeChannelNum = count;
		}
	}
}