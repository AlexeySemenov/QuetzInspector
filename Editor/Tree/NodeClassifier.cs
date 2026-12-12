using System;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Unity;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>Decides a node's kind, its golden-master record kind and Unity's drawer for it.</summary>
    internal static class NodeClassifier
    {
        public static void Classify(QuetzProperty node)
        {
            node.RecordKind = GoldenMasterKinds.Value;
            SerializedProperty property = node.SerializedProperty;
            MemberEntry member = node.Member;
            if (member != null && member.Category == MemberCategory.Method)
            {
                node.Kind = PropertyKind.Method;
                node.RecordKind = GoldenMasterKinds.Method;
                return;
            }

            if (property == null)
            {
                node.Kind = PropertyKind.Reflected;
                node.RecordKind = ReflectedRecordKind(node);
                return;
            }

            if (property.propertyType == SerializedPropertyType.ManagedReference)
            {
                node.Kind = PropertyKind.ManagedReference;
                node.RecordKind = GoldenMasterKinds.ManagedReference;
                node.Managed = new ManagedInfo();
                return;
            }

            if (property.isFixedBuffer)
            {
                node.Kind = PropertyKind.UnityDefault;
                return;
            }

            if (property.isArray && property.propertyType != SerializedPropertyType.String)
            {
                ClassifyCollection(node, property);
                return;
            }

            // An InlineEditor on the member, or on its type's class (TypeMembers.CollectAttributes adds the type's attributes to the member's).
            if (property.propertyType == SerializedPropertyType.ObjectReference && member != null && member.HasAttribute<InlineEditorAttribute>())
            {
                node.Kind = PropertyKind.InlineEditor;
                node.RecordKind = GoldenMasterKinds.InlineEditor;
                node.Inline = new InlineInfo(member.GetAttribute<InlineEditorAttribute>());
                return;
            }

            node.UnityDrawer = UnityInternals.GetDrawerInfo(property);
            if (member != null && member.HasAttribute<MinAttribute>())
            {
                // Unity's [Min] row (Decisions.md, L4), whatever the drawer lookup says.
                node.Kind = PropertyKind.UnityDrawn;
                return;
            }

            if (IsUnityTextArea(node.UnityDrawer, member, property))
            {
                // Odin's TextArea drawer replaces Unity's own for [TextArea] (Decisions.md, K5): a leaf with the TextArea terminal.
                node.Kind = PropertyKind.Leaf;
                return;
            }

            if (IsUnityDelayedField(node.UnityDrawer, member, property))
            {
                // Unity's own drawer for [Delayed] draws the field inside its property scope, where Escape writes the values another
                // number field left in Unity's text editor; the leaf's delayed variant keeps only the label in that scope.
                node.Kind = PropertyKind.Leaf;
                return;
            }

            if (node.UnityDrawer.HasDrawer)
            {
                if (node.UnityDrawer.HasImgui)
                {
                    node.Kind = PropertyKind.UnityDrawn;
                    return;
                }

                if (property.propertyType == SerializedPropertyType.ObjectReference)
                {
                    // A4: a Unity object whose drawer exists only in UI Toolkit is an object field.
                    node.Kind = PropertyKind.Leaf;
                    return;
                }

                // D6: any other type without an IMGUI drawer is drawn by Quetz.
            }

            ClassifyByType(node, property);
        }

        /// <summary>
        /// An array or List&lt;T&gt;: a list node, unless a Unity attribute drawer applies to the whole collection (6000.3's applyToCollection), which
        /// draws it as Unity draws it.
        /// </summary>
        private static void ClassifyCollection(QuetzProperty node, SerializedProperty property)
        {
            node.RecordKind = GoldenMasterKinds.List;
            node.UnityDrawer = UnityInternals.GetDrawerInfo(property);
            if (node.UnityDrawer.HasDrawer && node.UnityDrawer.HasImgui)
            {
                node.Kind = PropertyKind.UnityDrawn;
                return;
            }

            node.Kind = PropertyKind.List;
            Type elementType = node.ValueType != null ? Activation.InspectorFeatureScanner.GetCollectionElementType(node.ValueType) : null;
            node.List = new ListInfo(ListSettings.For(node.Member), elementType, property.FindPropertyRelative("Array.size"));
        }

        /// <summary>ValueDropdown draws the member (Decisions.md Q17): a serialized leaf or a [ShowInInspector] member, with a getter named.</summary>
        public static bool DrawsValueDropdown(QuetzProperty node)
        {
            ValueDropdownAttribute dropdown = node.Member?.GetAttribute<ValueDropdownAttribute>();
            return dropdown != null && !string.IsNullOrEmpty(dropdown.ValuesGetter) && (node.Kind == PropertyKind.Leaf || node.Kind == PropertyKind.Reflected);
        }

        /// <summary>
        /// AssetSelector draws the member (Q18), and Odin records its label hidden: a Unity-object leaf or [ShowInInspector] member without a
        /// ValueDropdown. An interface-typed member keeps its reflected line and its label.
        /// </summary>
        public static bool DrawsAssetSelector(QuetzProperty node)
        {
            if (node.Member == null || !node.Member.HasAttribute<AssetSelectorAttribute>() || DrawsValueDropdown(node))
            {
                return false;
            }

            switch (node.Kind)
            {
                case PropertyKind.Leaf:
                    return node.SerializedProperty != null && node.SerializedProperty.propertyType == SerializedPropertyType.ObjectReference;
                case PropertyKind.Reflected:
                    return node.ValueType != null && typeof(Object).IsAssignableFrom(node.ValueType);
                default:
                    return false;
            }
        }

        /// <summary>The ValueDropdown getter of a member that ValueDropdown draws: a member name or "@expression"; null otherwise.</summary>
        public static ValueSlot DropdownGetter(QuetzProperty node)
        {
            if (!DrawsValueDropdown(node))
            {
                return null;
            }

            string getter = node.Member.GetAttribute<ValueDropdownAttribute>().ValuesGetter;
            Type owner = node.Member.Member?.DeclaringType ?? node.Tree.RootType;
            return ValueSlot.Create(getter, SlotKeys.Make(owner, node.Member.Name, "ValueDropdown", "ValuesGetter", getter));
        }

        /// <summary>A number or text field whose only Unity drawer is Unity's built-in one for its [Delayed].</summary>
        private static bool IsUnityDelayedField(UnityDrawerInfo drawer, MemberEntry member, SerializedProperty property)
        {
            if (member == null || !drawer.HasDrawer || !drawer.IsAttributeBound || drawer.DrawerCount > 1 || !member.HasAttribute<DelayedAttribute>())
            {
                return false;
            }

            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.Float:
                case SerializedPropertyType.String:
                    break;
                default:
                    return false;
            }

            // The drawer list without Unity's internals creates drawers without their attribute.
            object attribute = drawer.Drawer.attribute;
            return (attribute == null || attribute is DelayedAttribute) && drawer.Drawer.GetType().Assembly == typeof(PropertyDrawer).Assembly;
        }

        /// <summary>A string whose only Unity drawer is Unity's built-in one for its [TextArea] ([Multiline] keeps Unity's drawer).</summary>
        private static bool IsUnityTextArea(UnityDrawerInfo drawer, MemberEntry member, SerializedProperty property)
        {
            if (member == null || !drawer.HasDrawer || !drawer.IsAttributeBound || drawer.DrawerCount > 1 || property.propertyType != SerializedPropertyType.String ||
                !member.HasAttribute<TextAreaAttribute>())
            {
                return false;
            }

            // The drawer list without Unity's internals creates drawers without their attribute.
            object attribute = drawer.Drawer.attribute;
            return (attribute == null || attribute is TextAreaAttribute) && drawer.Drawer.GetType().Assembly == typeof(PropertyDrawer).Assembly;
        }

        private static void ClassifyByType(QuetzProperty node, SerializedProperty property)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.Boolean:
                case SerializedPropertyType.Float:
                case SerializedPropertyType.String:
                case SerializedPropertyType.Color:
                case SerializedPropertyType.ObjectReference:
                case SerializedPropertyType.LayerMask:
                case SerializedPropertyType.Enum:
                case SerializedPropertyType.AnimationCurve:
                case SerializedPropertyType.Gradient:
                case SerializedPropertyType.Quaternion:
                    node.Kind = PropertyKind.Leaf;
                    return;
                case SerializedPropertyType.Vector2:
                case SerializedPropertyType.Vector2Int:
                    node.Kind = PropertyKind.Vector;
                    node.ComponentCount = 2;
                    return;
                case SerializedPropertyType.Vector3:
                case SerializedPropertyType.Vector3Int:
                    node.Kind = PropertyKind.Vector;
                    node.ComponentCount = 3;
                    return;
                case SerializedPropertyType.Vector4:
                    node.Kind = PropertyKind.Vector;
                    node.ComponentCount = 4;
                    return;
                case SerializedPropertyType.Rect:
                    node.Kind = PropertyKind.RectFoldout;
                    return;
                case SerializedPropertyType.Generic:
                case SerializedPropertyType.BoundsInt:
                case SerializedPropertyType.Bounds:
                case SerializedPropertyType.RectInt:
                case SerializedPropertyType.Hash128:
                    // Odin draws Unity's bound and hash structs as foldout composites over their serialized children (Decisions.md, L30).
                    node.Kind = PropertyKind.Composite;
                    node.IsInline = node.Member != null && node.Member.HasAttribute<InlinePropertyAttribute>();
                    return;
                default:
                    node.Kind = PropertyKind.UnityDefault;
                    return;
            }
        }

        /// <summary>Odin's record kind for a reflected member, from its declared type.</summary>
        private static string ReflectedRecordKind(QuetzProperty node)
        {
            Type valueType = node.ValueType;
            if (valueType == null)
            {
                return GoldenMasterKinds.Value;
            }

            if (valueType.IsArray || Activation.InspectorFeatureScanner.GetCollectionElementType(valueType) != null)
            {
                return GoldenMasterKinds.List;
            }

            if (typeof(Object).IsAssignableFrom(valueType) && node.Member != null && node.Member.HasAttribute<InlineEditorAttribute>())
            {
                return GoldenMasterKinds.InlineEditor;
            }

            return GoldenMasterKinds.Value;
        }

        /// <summary>
        /// The declared type of a native serialized child that has no managed field, from Unity's property type. A native byte reads as an
        /// int, as Odin draws and records Hash128's bytes (Decisions.md, L30).
        /// </summary>
        public static Type NativeValueType(SerializedProperty property)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                    switch (property.type)
                    {
                        case "long":
                            return typeof(long);
                        case "uint":
                            return typeof(uint);
                        case "ulong":
                            return typeof(ulong);
                        case "short":
                            return typeof(short);
                        case "ushort":
                            return typeof(ushort);
                        case "sbyte":
                            return typeof(sbyte);
                        default:
                            return typeof(int);
                    }
                case SerializedPropertyType.Boolean:
                    return typeof(bool);
                case SerializedPropertyType.Float:
                    return property.type == "double" ? typeof(double) : typeof(float);
                case SerializedPropertyType.String:
                    return typeof(string);
                case SerializedPropertyType.Color:
                    return typeof(Color);
                case SerializedPropertyType.ObjectReference:
                    return typeof(Object);
                case SerializedPropertyType.LayerMask:
                    return typeof(LayerMask);
                case SerializedPropertyType.Vector2:
                    return typeof(Vector2);
                case SerializedPropertyType.Vector3:
                    return typeof(Vector3);
                case SerializedPropertyType.Vector4:
                    return typeof(Vector4);
                case SerializedPropertyType.Rect:
                    return typeof(Rect);
                case SerializedPropertyType.Character:
                    return typeof(char);
                case SerializedPropertyType.AnimationCurve:
                    return typeof(AnimationCurve);
                case SerializedPropertyType.Bounds:
                    return typeof(Bounds);
                case SerializedPropertyType.Gradient:
                    return typeof(Gradient);
                case SerializedPropertyType.Quaternion:
                    return typeof(Quaternion);
                case SerializedPropertyType.Vector2Int:
                    return typeof(Vector2Int);
                case SerializedPropertyType.Vector3Int:
                    return typeof(Vector3Int);
                case SerializedPropertyType.RectInt:
                    return typeof(RectInt);
                case SerializedPropertyType.BoundsInt:
                    return typeof(BoundsInt);
                case SerializedPropertyType.Hash128:
                    return typeof(Hash128);
                default:
                    return null;
            }
        }
    }
}