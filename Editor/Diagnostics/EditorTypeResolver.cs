using System;
using System.Reflection;
using PD.QuetzInspector.Editor.Utilities;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// Names the editor type Unity would pick for an object or a type without creating it, because creating a project editor
    /// runs its OnEnable and its side effects. Unity has no public lookup, so this calls the internal CustomEditorAttributes
    /// queries and answers "unknown" when they change.
    /// </summary>
    internal static class EditorTypeResolver
    {
        public const string Unknown = "<unknown>";
        public const string Default = "<default>";

        private static readonly Type customEditorAttributes = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.CustomEditorAttributes");

        // 2022.3 takes a UnityEngine.Object, 6000.3 a System.Object.
        private static readonly MethodInfo findForObject = FindLookup("FindCustomEditorType", typeof(Object));
        private static readonly MethodInfo findForType = FindLookup("FindCustomEditorTypeByType", typeof(Type));

        /// <summary>
        /// The editor that draws the objects: Unity's pick, or <see cref="Default"/> for several objects whose type has a single-object
        /// editor of its own, which Quetz's fallback editor leaves to Unity's default inspector (Decisions.md, K37).
        /// </summary>
        public static string Resolve(Object[] targets)
        {
            if (targets == null || targets.Length == 0 || targets[0] == null)
            {
                return Unknown;
            }

            return LeavesPairToUnity(targets) ? Default : Invoke(findForObject, targets[0], targets.Length > 1);
        }

        /// <summary>
        /// Several objects whose type has an editor of its own that edits one object at a time, where Unity picks a Quetz fallback editor for
        /// the selection only because that editor can edit several. Without the fallback Unity would draw its default inspector (Decisions.md,
        /// K37).
        /// </summary>
        public static bool LeavesPairToUnity(Object[] targets)
        {
            if (targets == null || targets.Length < 2 || targets[0] == null)
            {
                return false;
            }

            if (!TryLookup(findForObject, targets[0], false, out Type single) || single == null || IsFallback(single))
            {
                return false;
            }

            return TryLookup(findForObject, targets[0], true, out Type multiple) && multiple != null && IsFallback(multiple);
        }

        private static bool IsFallback(Type editorType)
        {
            return editorType == typeof(Editors.QuetzMonoBehaviourFallbackEditor) || editorType == typeof(Editors.QuetzScriptableObjectFallbackEditor);
        }

        public static string ResolveForType(Type type)
        {
            return type == null ? Unknown : Invoke(findForType, type, false);
        }

        /// <summary>The editor type Unity would pick for the objects, or null when it would use its default inspector or the lookup failed.</summary>
        public static Type ResolveType(Object[] targets)
        {
            if (targets == null || targets.Length == 0 || targets[0] == null)
            {
                return null;
            }

            TryLookup(findForObject, targets[0], targets.Length > 1, out Type editorType);
            return editorType;
        }

        private static string Invoke(MethodInfo lookup, object target, bool multiEdit)
        {
            if (!TryLookup(lookup, target, multiEdit, out Type editorType))
            {
                return Unknown;
            }

            return editorType != null ? TypeNames.Format(editorType) : Default;
        }

        private static bool TryLookup(MethodInfo lookup, object target, bool multiEdit, out Type editorType)
        {
            editorType = null;
            if (lookup == null)
            {
                return false;
            }

            try
            {
                editorType = lookup.Invoke(null, new[] { target, multiEdit }) as Type;
                return true;
            }
            catch (Exception exception) when (exception is TargetInvocationException || exception is ArgumentException ||
                exception is MemberAccessException)
            {
                return false;
            }
        }

        private static MethodInfo FindLookup(string name, Type argument)
        {
            if (customEditorAttributes == null)
            {
                return null;
            }

            foreach (MethodInfo method in customEditorAttributes.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                ParameterInfo[] parameters = method.GetParameters();
                if (method.Name == name && parameters.Length == 2 && parameters[0].ParameterType.IsAssignableFrom(argument) &&
                    parameters[1].ParameterType == typeof(bool) && method.ReturnType == typeof(Type))
                {
                    return method;
                }
            }

            return null;
        }
    }
}