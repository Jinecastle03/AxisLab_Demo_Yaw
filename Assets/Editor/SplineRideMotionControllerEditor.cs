using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(SplineRideMotionController))]
public class SplineRideMotionControllerEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        DrawDefaultInspector();
        serializedObject.ApplyModifiedProperties();

        SplineRideMotionController controller = (SplineRideMotionController)target;

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Runtime Controls", EditorStyles.boldLabel);

        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            EditorGUILayout.BeginHorizontal();

            if (GUILayout.Button("Play Ride"))
                controller.PlayRide();

            if (GUILayout.Button("Pause Ride"))
                controller.PauseRide();

            if (GUILayout.Button("Reset Ride"))
                controller.ResetRide();

            EditorGUILayout.EndHorizontal();
        }

        if (!Application.isPlaying)
        {
            EditorGUILayout.HelpBox("Enter Play Mode to use runtime ride controls. Reset Ride still moves the preview back to the start.", MessageType.Info);

            if (GUILayout.Button("Reset Preview To Start"))
            {
                controller.ResetRide();
                EditorUtility.SetDirty(controller);
            }
        }
    }
}
