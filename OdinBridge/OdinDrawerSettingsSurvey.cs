using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using PD.QuetzInspector.Editor.Diagnostics;
using Sirenix.OdinInspector.Editor;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.OdinBridge
{
    /// <summary>
    /// Dumps every public setting of Odin's drawer configuration as this user sees it. Odin keeps list paging, page size,
    /// open-by-default and similar defaults per user, so each designer runs this once and the files decide Quetz's list
    /// defaults (Phase 0, question 12).
    /// </summary>
    internal static class OdinDrawerSettingsSurvey
    {
        [MenuItem("Tools/Quetz/Golden Master/Dump Odin Drawer Settings")]
        private static void Dump()
        {
            DrawerSettingsDump dump = new DrawerSettingsDump
            {
                project = GoldenMasterEnvironment.ProjectName,
                unity = Application.unityVersion,
                odin = OdinFeatures.Version,
                user = Environment.UserName,
                skin = EditorGUIUtility.isProSkin ? "dark" : "light",
                generatedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
            };

            AddSettings(dump.settings, nameof(GeneralDrawerConfig), GeneralDrawerConfig.Instance);
            AddSettings(dump.settings, nameof(InspectorConfig), InspectorConfig.Instance);
            AddSettings(dump.settings, nameof(PersistentContextCache), PersistentContextCache.Instance);

            string fileName = $"odin-drawer-settings-{dump.project}-{Sanitize(dump.user)}.json";
            string path = Path.Combine(GoldenMasterEnvironment.ProjectRoot, GoldenMasterEnvironment.OutputFolder, fileName).Replace('\\', '/');
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                File.WriteAllText(path, JsonUtility.ToJson(dump, true));
                Debug.Log($"[Quetz] Odin drawer settings written to {path} ({dump.settings.Count} values).");
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Debug.LogError($"[Quetz] Cannot write '{path}': {exception.Message}");
            }
        }

        private static void AddSettings(List<DrawerSetting> settings, string owner, object instance)
        {
            if (instance == null)
            {
                return;
            }

            List<PropertyInfo> properties = new List<PropertyInfo>(instance.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public));
            properties.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            foreach (PropertyInfo property in properties)
            {
                if (!property.CanRead || property.GetIndexParameters().Length > 0 || property.DeclaringType == typeof(UnityEngine.Object) ||
                    property.DeclaringType == typeof(ScriptableObject))
                {
                    continue;
                }

                string value;
                try
                {
                    value = GoldenMasterFormat.FormatValue(property.GetValue(instance));
                }
                catch (Exception exception)
                {
                    // A setting Odin cannot report on this machine is recorded as such.
                    value = $"<{(exception.InnerException ?? exception).GetType().Name}>";
                }

                settings.Add(new DrawerSetting { owner = owner, name = property.Name, value = value });
            }
        }

        private static string Sanitize(string text)
        {
            char[] characters = (text ?? "user").ToCharArray();
            for (int i = 0; i < characters.Length; i++)
            {
                if (!char.IsLetterOrDigit(characters[i]) && characters[i] != '-' && characters[i] != '_')
                {
                    characters[i] = '_';
                }
            }

            return new string(characters);
        }

        [Serializable]
        private sealed class DrawerSettingsDump
        {
            public string project;
            public string unity;
            public string odin;
            public string user;
            public string skin;
            public string generatedUtc;
            public List<DrawerSetting> settings = new List<DrawerSetting>();
        }

        [Serializable]
        private sealed class DrawerSetting
        {
            public string owner;
            public string name;
            public string value;
        }
    }
}