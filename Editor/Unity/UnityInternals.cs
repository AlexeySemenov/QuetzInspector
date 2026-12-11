using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using PD.QuetzInspector.Editor.Resolvers;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Unity
{
    /// <summary>
    /// The one place that reads Unity's internal drawer registry (Spikes.md R1-R5). Members are bound once per domain by name and exact
    /// parameter types, and the hot ones are compiled into delegates. When a required member is missing the class is degraded, says so
    /// once, and answers from public reflection only (<see cref="PublicDrawerRegistry"/>).
    /// </summary>
    internal static class UnityInternals
    {
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly List<string> missing = new List<string>();
        private static readonly Func<SerializedProperty, object> getHandler;
        private static readonly Func<object, PropertyDrawer> handlerDrawer;
        private static readonly Func<object, List<DecoratorDrawer>> handlerDecorators;
        private static readonly Func<object, List<PropertyDrawer>> handlerDrawers;
        private static readonly Func<object, bool> getSkipDecorators;
        private static readonly Action<object, bool> setSkipDecorators;
        private static readonly Func<bool> guiIsExiting;
        private static readonly FieldInfo decoratorAttribute;
        private static readonly FieldInfo drawerAttribute;
        private static readonly FieldInfo drawerField;
        private static readonly MethodInfo findCustomEditorType = FindCustomEditorLookup();
        private static readonly MethodInfo drawerTypeForType;
        private static readonly bool drawerTypeForTypeTakesPipelines;
        private static readonly Dictionary<Type, bool> imguiDrawers = new Dictionary<Type, bool>();
        private static readonly Dictionary<Type, bool> imguiDecorators = new Dictionary<Type, bool>();
        private static readonly Type[] onGuiParameters = { typeof(Rect), typeof(SerializedProperty), typeof(GUIContent) };
        private static readonly Type[] decoratorOnGuiParameters = { typeof(Rect) };
        private static bool reported;

        static UnityInternals()
        {
            Assembly editor = typeof(EditorGUI).Assembly;
            Type utility = editor.GetType("UnityEditor.ScriptAttributeUtility");
            Type handlerType = editor.GetType("UnityEditor.PropertyHandler");
            if (utility == null)
            {
                missing.Add("ScriptAttributeUtility");
            }

            if (handlerType == null)
            {
                missing.Add("PropertyHandler");
            }

            MethodInfo getHandlerMethod = utility?.GetMethod("GetHandler", AnyStatic, null, new[] { typeof(SerializedProperty) }, null);
            if (getHandlerMethod == null || handlerType == null || getHandlerMethod.ReturnType != handlerType)
            {
                missing.Add("GetHandler");
            }
            else
            {
                getHandler = CompileGetHandler(getHandlerMethod);
            }

            PropertyInfo drawerProperty = handlerType?.GetProperty("propertyDrawer", AnyInstance);
            if (drawerProperty == null || drawerProperty.PropertyType != typeof(PropertyDrawer) || drawerProperty.GetGetMethod(true) == null)
            {
                missing.Add("propertyDrawer");
            }
            else
            {
                handlerDrawer = CompileGetter<PropertyDrawer>(handlerType, drawerProperty);
            }

            PropertyInfo decoratorsProperty = handlerType?.GetProperty("decoratorDrawers", AnyInstance);
            if (decoratorsProperty == null || decoratorsProperty.PropertyType != typeof(List<DecoratorDrawer>) || decoratorsProperty.GetGetMethod(true) == null)
            {
                missing.Add("decoratorDrawers");
            }
            else
            {
                handlerDecorators = CompileGetter<List<DecoratorDrawer>>(handlerType, decoratorsProperty);
            }

            // Optional members: without them Quetz draws decorators the A6 way, or counts one drawer per property.
            FieldInfo drawersField = handlerType?.GetField("m_PropertyDrawers", AnyInstance);
            if (drawersField != null && drawersField.FieldType == typeof(List<PropertyDrawer>))
            {
                handlerDrawers = CompileFieldGetter<List<PropertyDrawer>>(handlerType, drawersField);
            }

            PropertyInfo skipProperty = handlerType?.GetProperty("skipDecoratorDrawers", AnyInstance);
            if (skipProperty != null && skipProperty.PropertyType == typeof(bool) && skipProperty.GetGetMethod(true) != null && skipProperty.GetSetMethod(true) != null)
            {
                getSkipDecorators = CompileGetter<bool>(handlerType, skipProperty);
                setSkipDecorators = CompileSetter(handlerType, skipProperty);
            }

            // Degraded mode creates drawers itself and gives them what Unity's handler sets: the attribute and the field.
            decoratorAttribute = InstanceField(typeof(DecoratorDrawer), "m_Attribute", typeof(PropertyAttribute));
            drawerAttribute = InstanceField(typeof(PropertyDrawer), "m_Attribute", typeof(PropertyAttribute));
            drawerField = InstanceField(typeof(PropertyDrawer), "m_FieldInfo", typeof(FieldInfo));

            PropertyInfo exitingProperty = typeof(GUIUtility).GetProperty("guiIsExiting", AnyStatic);
            if (exitingProperty != null && exitingProperty.PropertyType == typeof(bool) && exitingProperty.GetGetMethod(true) != null)
            {
                guiIsExiting = CompileStaticGetter(exitingProperty);
            }

            if (utility != null)
            {
                foreach (MethodInfo method in utility.GetMethods(AnyStatic))
                {
                    if (method.Name != "GetDrawerTypeForType" || method.ReturnType != typeof(Type))
                    {
                        continue;
                    }

                    ParameterInfo[] parameters = method.GetParameters();
                    if (parameters.Length == 2 && parameters[0].ParameterType == typeof(Type) && parameters[1].ParameterType == typeof(bool))
                    {
                        drawerTypeForType = method;
                        drawerTypeForTypeTakesPipelines = false;
                    }
                    else if (parameters.Length == 3 && parameters[0].ParameterType == typeof(Type) && parameters[1].ParameterType == typeof(Type[]) &&
                        parameters[2].ParameterType == typeof(bool))
                    {
                        drawerTypeForType = method;
                        drawerTypeForTypeTakesPipelines = true;
                    }
                }
            }
        }

        /// <summary>A required internal member is missing: Unity drawers are drawn whole and decorators the A6 way.</summary>
        public static bool IsDegraded => missing.Count > 0;

        /// <summary>Unity drawers can be drawn without their decorators (skipDecoratorDrawers is bound; Spikes.md, R5 on 2022.3 and 6000.3).</summary>
        public static bool CanSkipDecorators => !IsDegraded && getSkipDecorators != null && setSkipDecorators != null;

        /// <summary>An ExitGUIException is unwinding: layout groups and BeginProperty must not be ended.</summary>
        public static bool GuiIsExiting
        {
            get
            {
                if (guiIsExiting != null)
                {
                    try
                    {
                        return guiIsExiting();
                    }
                    catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
                    {
                        // A changed Unity: fall back to what the tree's exception filter saw.
                        return ExitGuiObserver.IsExiting;
                    }
                }

                return ExitGuiObserver.IsExiting;
            }
        }

        public static bool HasGuiIsExiting => guiIsExiting != null;

        /// <summary>Unity's own choice for this property: drawer, IMGUI capability and decorators. Called when a node is built.</summary>
        public static UnityDrawerInfo GetDrawerInfo(SerializedProperty property)
        {
            if (IsDegraded)
            {
                ReportDegradedOnce();
                return PublicDrawerRegistry.Describe(property);
            }

            object handler;
            try
            {
                handler = getHandler(property);
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                // A property Unity cannot resolve has no drawer of its own; Quetz draws it.
                return default;
            }

            if (handler == null)
            {
                return default;
            }

            PropertyDrawer drawer = handlerDrawer(handler);
            List<DecoratorDrawer> decorators = handlerDecorators(handler);
            List<PropertyDrawer> drawers = handlerDrawers?.Invoke(handler);
            int count = drawers?.Count ?? (drawer != null ? 1 : 0);
            return new UnityDrawerInfo(drawer, drawer != null && CanDrawInImgui(drawer.GetType()), drawer != null && drawer.attribute != null, count, decorators);
        }

        /// <summary>The height Unity reserves for the property, without its decorators when <paramref name="skipDecorators"/> and possible.</summary>
        public static float GetHeight(SerializedProperty property, GUIContent label, bool includeChildren, bool skipDecorators)
        {
            if (!skipDecorators || !CanSkipDecorators)
            {
                return EditorGUI.GetPropertyHeight(property, label, includeChildren);
            }

            object handler = getHandler(property);
            if (handler == null)
            {
                return EditorGUI.GetPropertyHeight(property, label, includeChildren);
            }

            bool previous = getSkipDecorators(handler);
            setSkipDecorators(handler, true);
            try
            {
                return EditorGUI.GetPropertyHeight(property, label, includeChildren);
            }
            finally
            {
                // Unity caches the handler, so the flag goes back whatever happens.
                setSkipDecorators(handler, previous);
            }
        }

        /// <summary>Unity's field for the property in <paramref name="rect"/>, without its decorators when <paramref name="skipDecorators"/> and possible.</summary>
        public static void DrawField(Rect rect, SerializedProperty property, GUIContent label, bool includeChildren, bool skipDecorators)
        {
            if (!skipDecorators || !CanSkipDecorators)
            {
                EditorGUI.PropertyField(rect, property, label, includeChildren);
                return;
            }

            object handler = getHandler(property);
            if (handler == null)
            {
                EditorGUI.PropertyField(rect, property, label, includeChildren);
                return;
            }

            bool previous = getSkipDecorators(handler);
            setSkipDecorators(handler, true);
            try
            {
                EditorGUI.PropertyField(rect, property, label, includeChildren);
            }
            finally
            {
                setSkipDecorators(handler, previous);
            }
        }

        /// <summary>Secondary lookup: the drawer type Unity registers for a type, or null.</summary>
        public static Type GetDrawerTypeForType(Type type, bool isManagedReference)
        {
            if (drawerTypeForType == null)
            {
                return PublicDrawerRegistry.FindDrawerType(type);
            }

            object[] arguments = drawerTypeForTypeTakesPipelines ? new object[] { type, null, isManagedReference } : new object[] { type, isManagedReference };
            try
            {
                return drawerTypeForType.Invoke(null, arguments) as Type;
            }
            catch (Exception exception) when (exception is TargetInvocationException || exception is ArgumentException || exception is MemberAccessException)
            {
                return PublicDrawerRegistry.FindDrawerType(type);
            }
        }

        /// <summary>R3: a drawer draws in IMGUI when it overrides the public OnGUI(Rect, SerializedProperty, GUIContent).</summary>
        public static bool CanDrawInImgui(Type drawerType)
        {
            if (drawerType == null)
            {
                return false;
            }

            if (!imguiDrawers.TryGetValue(drawerType, out bool imgui))
            {
                MethodInfo onGui = drawerType.GetMethod("OnGUI", BindingFlags.Instance | BindingFlags.Public, null, onGuiParameters, null);
                imgui = onGui != null && onGui.DeclaringType != typeof(PropertyDrawer);
                imguiDrawers.Add(drawerType, imgui);
            }

            return imgui;
        }

        /// <summary>A decorator draws in IMGUI when it overrides the public OnGUI(Rect).</summary>
        public static bool CanDecoratorDrawInImgui(Type decoratorType)
        {
            if (decoratorType == null)
            {
                return false;
            }

            if (!imguiDecorators.TryGetValue(decoratorType, out bool imgui))
            {
                MethodInfo onGui = decoratorType.GetMethod("OnGUI", BindingFlags.Instance | BindingFlags.Public, null, decoratorOnGuiParameters, null);
                imgui = onGui != null && onGui.DeclaringType != typeof(DecoratorDrawer);
                imguiDecorators.Add(decoratorType, imgui);
            }

            return imgui;
        }

        /// <summary>The members found missing, for diagnostics.</summary>
        public static string MissingMembers => string.Join(", ", missing);

        /// <summary>
        /// The custom editor type Unity would pick for <paramref name="target"/> (Diagnostics' EditorTypeResolver asks the same internal query),
        /// without creating it; null for Unity's default inspector or when the query is unavailable, logged once. An inline editor uses it to
        /// let a project's or a package's own editor draw its object (Decisions.md, K30).
        /// </summary>
        public static Type FindCustomEditorType(UnityEngine.Object target, bool multiEdit)
        {
            if (target == null)
            {
                return null;
            }

            if (findCustomEditorType == null)
            {
                InvokeGuard.LogOnce("unity-internals:FindCustomEditorType",
                    "Unity's CustomEditorAttributes.FindCustomEditorType was not found; inline editors draw Quetz's nested tree for every object.");
                return null;
            }

            try
            {
                return findCustomEditorType.Invoke(null, new object[] { target, multiEdit }) as Type;
            }
            catch (Exception exception) when (exception is TargetInvocationException || exception is ArgumentException || exception is MemberAccessException)
            {
                InvokeGuard.LogOnce("unity-internals:FindCustomEditorType:" + exception.GetType().Name,
                    $"Unity's CustomEditorAttributes.FindCustomEditorType failed ({exception.GetType().Name}); the inline editor draws Quetz's nested tree.");
                return null;
            }
        }

        /// <summary>CustomEditorAttributes.FindCustomEditorType(object or UnityEngine.Object, bool): 2022.3 takes a UnityEngine.Object, 6000.3 an object.</summary>
        private static MethodInfo FindCustomEditorLookup()
        {
            Type attributes = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.CustomEditorAttributes");
            if (attributes == null)
            {
                return null;
            }

            foreach (MethodInfo method in attributes.GetMethods(AnyStatic))
            {
                ParameterInfo[] parameters = method.GetParameters();
                if (method.Name == "FindCustomEditorType" && parameters.Length == 2 && parameters[0].ParameterType.IsAssignableFrom(typeof(UnityEngine.Object)) &&
                    parameters[1].ParameterType == typeof(bool) && method.ReturnType == typeof(Type))
                {
                    return method;
                }
            }

            return null;
        }

        /// <summary>
        /// Gives a decorator created by <see cref="PublicDrawerRegistry"/> the attribute Unity's handler would set. False when that member
        /// is missing too: the decorator must not be used, its attribute would read null.
        /// </summary>
        public static bool BindDecorator(DecoratorDrawer decorator, PropertyAttribute attribute)
        {
            return SetField(decoratorAttribute, decorator, attribute);
        }

        /// <summary>Gives a drawer created by <see cref="PublicDrawerRegistry"/> its field and, when attribute-bound, its attribute.</summary>
        public static void BindDrawer(PropertyDrawer drawer, FieldInfo field, PropertyAttribute attribute)
        {
            SetField(drawerField, drawer, field);
            SetField(drawerAttribute, drawer, attribute);
        }

        private static FieldInfo InstanceField(Type owner, string name, Type fieldType)
        {
            FieldInfo field = owner.GetField(name, AnyInstance);
            return field != null && field.FieldType == fieldType ? field : null;
        }

        private static bool SetField(FieldInfo field, object owner, object value)
        {
            if (field == null)
            {
                return false;
            }

            try
            {
                field.SetValue(owner, value);
                return true;
            }
            catch (Exception exception) when (exception is FieldAccessException || exception is ArgumentException || exception is TargetException)
            {
                return false;
            }
        }

        private static void ReportDegradedOnce()
        {
            if (reported)
            {
                return;
            }

            reported = true;
            string decorators = decoratorAttribute == null ? " DecoratorDrawer.m_Attribute is missing too: decorators on fields Quetz draws are skipped." : "";
            Debug.LogWarning($"[Quetz] Unity's drawer lookup changed (missing: {MissingMembers}). Fields with Unity drawers are drawn by PropertyField; " +
                "their decorators draw below Quetz messages." + decorators);
        }

        private static Func<SerializedProperty, object> CompileGetHandler(MethodInfo method)
        {
            try
            {
                ParameterExpression property = Expression.Parameter(typeof(SerializedProperty), "property");
                return Expression.Lambda<Func<SerializedProperty, object>>(Expression.Convert(Expression.Call(method, property), typeof(object)), property).Compile();
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is NotSupportedException ||
                exception is MemberAccessException)
            {
                LogCompileFallback(method.Name, exception);
                object[] arguments = new object[1];
                return property =>
                {
                    arguments[0] = property;
                    return method.Invoke(null, arguments);
                };
            }
        }

        private static Func<object, T> CompileGetter<T>(Type ownerType, PropertyInfo property)
        {
            try
            {
                ParameterExpression owner = Expression.Parameter(typeof(object), "owner");
                return Expression.Lambda<Func<object, T>>(Expression.Property(Expression.Convert(owner, ownerType), property), owner).Compile();
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is NotSupportedException ||
                exception is MemberAccessException)
            {
                LogCompileFallback(property.Name, exception);
                MethodInfo getter = property.GetGetMethod(true);
                return owner => (T)getter.Invoke(owner, null);
            }
        }

        private static Func<object, T> CompileFieldGetter<T>(Type ownerType, FieldInfo field)
        {
            try
            {
                ParameterExpression owner = Expression.Parameter(typeof(object), "owner");
                return Expression.Lambda<Func<object, T>>(Expression.Field(Expression.Convert(owner, ownerType), field), owner).Compile();
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is NotSupportedException ||
                exception is MemberAccessException)
            {
                LogCompileFallback(field.Name, exception);
                return owner => (T)field.GetValue(owner);
            }
        }

        private static Action<object, bool> CompileSetter(Type ownerType, PropertyInfo property)
        {
            try
            {
                ParameterExpression owner = Expression.Parameter(typeof(object), "owner");
                ParameterExpression value = Expression.Parameter(typeof(bool), "value");
                return Expression.Lambda<Action<object, bool>>(Expression.Assign(Expression.Property(Expression.Convert(owner, ownerType), property), value), owner, value)
                    .Compile();
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is NotSupportedException ||
                exception is MemberAccessException)
            {
                LogCompileFallback(property.Name, exception);
                MethodInfo setter = property.GetSetMethod(true);
                object[] arguments = new object[1];
                return (owner, value) =>
                {
                    arguments[0] = value;
                    setter.Invoke(owner, arguments);
                };
            }
        }

        private static Func<bool> CompileStaticGetter(PropertyInfo property)
        {
            try
            {
                return Expression.Lambda<Func<bool>>(Expression.Property(null, property)).Compile();
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is NotSupportedException ||
                exception is MemberAccessException)
            {
                LogCompileFallback(property.Name, exception);
                MethodInfo getter = property.GetGetMethod(true);
                return () => (bool)getter.Invoke(null, null);
            }
        }

        private static void LogCompileFallback(string member, Exception exception)
        {
            Debug.LogWarning($"[Quetz] Unity's internal member '{member}' could not be compiled ({exception.GetType().Name}); it is called through reflection.");
        }
    }
}