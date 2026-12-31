using SynthControl.Test;
using UnityEditor;
using UnityEngine;

namespace SynthControl.EditorTools
{
    /// <summary>
    /// The connection test's buttons and log in a window of their own, for testing on the Mac. It
    /// doesn't need the Game view, which stays black when Unity tries to start a headset there.
    /// </summary>
    public class ConnectionTestWindow : EditorWindow
    {
        [MenuItem("Window/SynthControl/Connection Test")]
        static void Open() => GetWindow<ConnectionTestWindow>("Connection Test");

        void OnGUI()
        {
            if (!EditorApplication.isPlaying)
            {
                GUILayout.Label("The test runs in Play mode.");
                if (GUILayout.Button("Play", GUILayout.Height(32))) EditorApplication.isPlaying = true;
                return;
            }
            if (EditorApplication.isPaused)
            {
                GUILayout.Label("Unity is paused, so nothing happens until you resume.");
                if (GUILayout.Button("Resume", GUILayout.Height(32))) EditorApplication.isPaused = false;
            }
            var test = FindAnyObjectByType<ConnectionTest>();
            if (test == null) GUILayout.Label("The open scene has no Connection Test object. Open the SynthControlVR scene.");
            else test.DrawControls();
        }

        void Update() => Repaint();
    }
}
