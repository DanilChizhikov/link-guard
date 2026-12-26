using UnityEditor;
using UnityEngine;

namespace DTech.LinkGuard.Editor.ProGuard
{
    internal static class ProGuardBuildSettings
    {
        public const string ProguardUserFilePath = "Assets/Plugins/Android/proguard-user.txt";

        internal const string ProjectSettingsAssetPath = "ProjectSettings/ProjectSettings.asset";
        private const string UseCustomProguardFileProperty = "useCustomProguardFile";

        public static bool IsAndroidTarget()
        {
            return EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android;
        }

        public static bool IsMinifyEnabled()
        {
            return PlayerSettings.Android.minifyRelease || PlayerSettings.Android.minifyDebug;
        }

        public static bool TryGetCustomProguardFileEnabled(out bool enabled)
        {
            return AccessCustomProguardFile(false, out enabled);
        }

        public static bool EnableCustomProguardFile()
        {
            if (AccessCustomProguardFile(true, out _))
            {
                return true;
            }

            Debug.LogWarning("[LinkGuard] [proguard] Could not toggle the custom proguard file setting. " +
                             "Enable 'Custom Proguard File' manually in Player Settings > Publishing Settings.");
            return false;
        }

        private static bool AccessCustomProguardFile(bool enable, out bool enabled)
        {
            foreach (Object settings in AssetDatabase.LoadAllAssetsAtPath(ProjectSettingsAssetPath))
            {
                if (settings == null)
                {
                    continue;
                }

                using SerializedObject serialized = new SerializedObject(settings);
                SerializedProperty property = serialized.FindProperty(UseCustomProguardFileProperty);
                if (property == null)
                {
                    continue;
                }

                if (enable && !property.boolValue)
                {
                    property.boolValue = true;
                    serialized.ApplyModifiedProperties();
                }

                enabled = property.boolValue;
                return true;
            }

            enabled = false;
            return false;
        }
    }
}
