using UnityEngine;
using UnityEditor;

namespace Frauma.Lux.Editor {
	[CustomEditor(typeof(FakeVolumetric))]
	[CanEditMultipleObjects]
	public class FakeVolumetricEditor : UnityEditor.Editor {
		public override void OnInspectorGUI() {
			DrawDefaultInspector();

			EditorGUILayout.Space();
			if (GUILayout.Button("Bake")) {
				foreach (Object volumetric in targets)
					((FakeVolumetric)volumetric).Bake();
				SceneView.RepaintAll();
			}
		}
	}
}
