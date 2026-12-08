using System;
using System.Collections;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Activation;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Editor.Utilities;
using Sirenix.OdinInspector.Editor;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using OdinHideLabel = Sirenix.OdinInspector.HideLabelAttribute;
using OdinInlineEditor = Sirenix.OdinInspector.InlineEditorAttribute;
using OdinLabelText = Sirenix.OdinInspector.LabelTextAttribute;
using OdinListDrawerSettings = Sirenix.OdinInspector.ListDrawerSettingsAttribute;
using OdinPropertyGroup = Sirenix.OdinInspector.PropertyGroupAttribute;
using OdinTableList = Sirenix.OdinInspector.TableListAttribute;

namespace PD.QuetzInspector.OdinBridge
{
    /// <summary>
    /// Turns a drawn Odin PropertyTree into golden-master records. It reads only Odin's public API: InspectorProperty,
    /// PropertyState, InspectorPropertyInfo and IPropertyValueEntry. A property counts as drawn once Odin has drawn it in
    /// this tree; children of a property that was never drawn are not visited.
    /// </summary>
    internal static class OdinPropertyRecorder
    {
        private const string ClipboardItem = "Paste Element";

        public static void Record(PropertyTree tree, List<GoldenMasterProperty> output)
        {
            PropertyChildren roots = tree.RootProperty.Children;
            for (int i = 0; i < roots.Count; i++)
            {
                Record(roots[i], 0, i, output);
            }
        }

        /// <summary>Opens every drawn property that has children and adds it to <paramref name="opened"/>; true when anything opened.</summary>
        public static bool ExpandDrawn(PropertyTree tree, List<InspectorProperty> opened)
        {
            int before = opened.Count;
            PropertyChildren roots = tree.RootProperty.Children;
            for (int i = 0; i < roots.Count; i++)
            {
                ExpandDrawn(roots[i], opened);
            }

            return opened.Count > before;
        }

        /// <summary>Closes what the forced pass opened, so expansion state that Odin shares between trees is left as it was.</summary>
        public static void CloseOpened(List<InspectorProperty> opened)
        {
            for (int i = opened.Count - 1; i >= 0; i--)
            {
                opened[i].State.Expanded = false;
            }

            opened.Clear();
        }

        /// <summary>Properties that are open and have children of which none was drawn: a forced expansion that had no effect.</summary>
        public static int CountOpenWithoutDrawnChildren(PropertyTree tree)
        {
            int count = 0;
            PropertyChildren roots = tree.RootProperty.Children;
            for (int i = 0; i < roots.Count; i++)
            {
                count += CountOpenWithoutDrawnChildren(roots[i]);
            }

            return count;
        }

        /// <summary>A fingerprint, at the precision the dump records, of what was drawn and where; equal on two frames means settled.</summary>
        public static long Signature(PropertyTree tree)
        {
            long signature = 17;
            PropertyChildren roots = tree.RootProperty.Children;
            for (int i = 0; i < roots.Count; i++)
            {
                signature = Signature(roots[i], signature);
            }

            return signature;
        }

        /// <summary>Records the context menus for the roles not captured yet: the first list header, its first row and the first composite.</summary>
        public static void RecordContextMenus(PropertyTree tree, GoldenMasterEntry entry, HashSet<string> capturedRoles)
        {
            InspectorProperty list = FindFirst(tree, property => Kind(property) == GoldenMasterKinds.List);
            InspectorProperty row = list != null && list.Children.Count > 0 && IsDrawn(list.Children[0]) ? list.Children[0] : null;
            InspectorProperty composite = FindFirst(tree, IsComposite);
            AddMenu(entry, GoldenMasterKinds.MenuListHeader, list, capturedRoles);
            AddMenu(entry, GoldenMasterKinds.MenuListRow, row, capturedRoles);
            AddMenu(entry, GoldenMasterKinds.MenuComposite, composite, capturedRoles);
        }

        private static void Record(InspectorProperty property, int depth, int siblingIndex, List<GoldenMasterProperty> output)
        {
            if (!IsDrawn(property))
            {
                return;
            }

            output.Add(Describe(property, depth, siblingIndex));
            PropertyChildren children = property.Children;
            for (int i = 0; i < children.Count; i++)
            {
                Record(children[i], depth + 1, i, output);
            }
        }

        private static void ExpandDrawn(InspectorProperty property, List<InspectorProperty> opened)
        {
            if (!IsDrawn(property))
            {
                return;
            }

            PropertyChildren children = property.Children;
            if (children.Count > 0 && !property.State.Expanded)
            {
                property.State.Expanded = true;
                opened.Add(property);
            }

            for (int i = 0; i < children.Count; i++)
            {
                ExpandDrawn(children[i], opened);
            }
        }

        private static int CountOpenWithoutDrawnChildren(InspectorProperty property)
        {
            if (!IsDrawn(property))
            {
                return 0;
            }

            PropertyChildren children = property.Children;
            bool anyChildDrawn = false;
            int count = 0;
            for (int i = 0; i < children.Count; i++)
            {
                anyChildDrawn |= IsDrawn(children[i]);
                count += CountOpenWithoutDrawnChildren(children[i]);
            }

            return count + (children.Count > 0 && property.State.Expanded && !anyChildDrawn ? 1 : 0);
        }

        private static long Signature(InspectorProperty property, long signature)
        {
            if (!IsDrawn(property))
            {
                return signature;
            }

            Rect rect = property.LastDrawnValueRect;
            signature = signature * 31 + Fixed(rect.x);
            signature = signature * 31 + Fixed(rect.y);
            signature = signature * 31 + Fixed(rect.width);
            signature = signature * 31 + Fixed(rect.height);
            signature = signature * 31 + (property.State.Expanded ? 1 : 0) + (property.State.Visible ? 2 : 0) + (property.State.Enabled ? 4 : 0);
            PropertyChildren children = property.Children;
            for (int i = 0; i < children.Count; i++)
            {
                signature = Signature(children[i], signature);
            }

            return signature;
        }

        private static long Fixed(float value)
        {
            return (long)Math.Round(GoldenMasterFormat.Round(value) * 100d);
        }

        private static bool IsDrawn(InspectorProperty property)
        {
            Rect rect = property.LastDrawnValueRect;
            return property.DrawCount > 0 || rect.width > 0f || rect.height > 0f;
        }

        private static GoldenMasterProperty Describe(InspectorProperty property, int depth, int siblingIndex)
        {
            InspectorPropertyInfo info = property.Info;
            bool isGroup = info.PropertyType == PropertyType.Group;
            bool isMethod = info.PropertyType == PropertyType.Method;
            Rect rect = property.LastDrawnValueRect;
            IPropertyValueEntry valueEntry = isGroup || isMethod ? null : property.ValueEntry;
            GoldenMasterProperty record = new GoldenMasterProperty
            {
                unityPath = GoldenMasterFormat.NormalizeUnityPath(property.UnityPropertyPath),
                kind = Kind(property),
                visible = property.State.Visible,
                enabled = property.State.Enabled,
                expanded = property.State.Expanded,
                depth = depth,
                siblingIndex = siblingIndex,
                attributes = AttributeNames(property),
                x = GoldenMasterFormat.Round(rect.x),
                y = GoldenMasterFormat.Round(rect.y),
                width = GoldenMasterFormat.Round(rect.width),
                height = GoldenMasterFormat.Round(rect.height)
            };

            DescribeLabel(property, record);
            if (isGroup)
            {
                OdinPropertyGroup group = info.GetAttribute<OdinPropertyGroup>();
                record.groupKind = GroupKind(group);
                record.groupId = group?.GroupID;
                record.path = GoldenMasterFormat.GroupPath(MemberPath(property.Parent), group?.GroupID ?? property.Name);
                return record;
            }

            record.path = GoldenMasterFormat.NormalizeOdinPath(property.Path, isMethod);
            InspectorProperty enclosingGroup = property.Parent != null && property.Parent.Info.PropertyType == PropertyType.Group ? property.Parent : null;
            if (enclosingGroup != null)
            {
                OdinPropertyGroup group = enclosingGroup.Info.GetAttribute<OdinPropertyGroup>();
                record.groupKind = GroupKind(group);
                record.groupId = group?.GroupID;
            }

            if (valueEntry == null)
            {
                return record;
            }

            record.valueType = TypeNames.Format(valueEntry.BaseValueType);
            record.valueState = ValueState(valueEntry);
            record.prefabOverride = valueEntry.ValueChangedFromPrefab || valueEntry.ListLengthChangedFromPrefab;
            object value = ReadValue(valueEntry, out string valueText);
            record.value = valueText;
            if (record.kind == GoldenMasterKinds.ManagedReference)
            {
                record.managedType = ManagedTypeName(value);
            }

            if (record.kind == GoldenMasterKinds.List)
            {
                DescribeList(property, valueEntry, value, record);
            }

            if (valueEntry.ValueCount > 1 && (record.kind == GoldenMasterKinds.ManagedReference || record.kind == GoldenMasterKinds.List))
            {
                DescribeTargets(valueEntry, record);
            }

            return record;
        }

        private static void DescribeLabel(InspectorProperty property, GoldenMasterProperty record)
        {
            if (OdinLabelProbe.TryGetLabel(property, out string text, out bool hidden))
            {
                record.label = text;
                record.labelHidden = hidden;
                record.labelSource = GoldenMasterKinds.LabelDrawn;
                return;
            }

            // Attribute drawers such as ValueDropdown or PreviewField end the chain before the probe; their label is derived
            // from the label attributes, the same way the Quetz side derives it.
            OdinLabelText labelText = property.GetAttribute<OdinLabelText>();
            if (property.GetAttribute<OdinHideLabel>() != null)
            {
                record.label = null;
                record.labelHidden = true;
                record.labelSource = GoldenMasterKinds.LabelDerived;
                return;
            }

            if (labelText != null && !string.IsNullOrEmpty(labelText.Text) && labelText.Text[0] != '$' && labelText.Text[0] != '@')
            {
                record.label = labelText.Text;
                record.labelHidden = false;
                record.labelSource = GoldenMasterKinds.LabelDerived;
                return;
            }

            record.label = property.Label?.text;
            record.labelHidden = property.Label == null;
            record.labelSource = GoldenMasterKinds.LabelCached;
        }

        private static void DescribeList(InspectorProperty property, IPropertyValueEntry valueEntry, object value, GoldenMasterProperty record)
        {
            GeneralDrawerConfig config = GeneralDrawerConfig.Instance;
            bool editable = property.State.Enabled && valueEntry.IsEditable;
            record.listCount = value is ICollection collection ? collection.Count : -1;
            OdinTableList table = property.GetAttribute<OdinTableList>();
            if (table != null)
            {
                editable &= !table.IsReadOnly;
                record.listPaging = table.ShowPagingHasValue ? table.ShowPaging : config.ShowPagingInTables;
                record.listPageSize = table.NumberOfItemsPerPage > 0 ? table.NumberOfItemsPerPage : config.NumberOfItemsPrPage;
                record.listDraggable = false;
                record.listAddVisible = editable && !table.HideToolbar;
                record.listRemoveVisible = editable;
                record.listFoldout = !table.AlwaysExpanded;
                return;
            }

            OdinListDrawerSettings settings = property.GetAttribute<OdinListDrawerSettings>();
            editable &= settings == null || !settings.IsReadOnlyHasValue || !settings.IsReadOnly;
            record.listPaging = settings == null || !settings.PagingHasValue || settings.ShowPaging;
            record.listPageSize = settings != null && settings.NumberOfItemsPerPageHasValue ? settings.NumberOfItemsPerPage : config.NumberOfItemsPrPage;
            record.listDraggable = editable && (settings == null || !settings.DraggableHasValue || settings.DraggableItems);
            record.listAddVisible = editable && (settings == null || !settings.HideAddButton);
            record.listRemoveVisible = editable && (settings == null || !settings.HideRemoveButton);
            record.listFoldout = settings == null || settings.ShowFoldout;
            record.listElementLabel = settings?.ListElementLabelName;
        }

        private static void DescribeTargets(IPropertyValueEntry valueEntry, GoldenMasterProperty record)
        {
            int count = valueEntry.ValueCount;
            string[] managedTypes = record.kind == GoldenMasterKinds.ManagedReference ? new string[count] : null;
            int[] counts = record.kind == GoldenMasterKinds.List ? new int[count] : null;
            for (int i = 0; i < count; i++)
            {
                object value;
                try
                {
                    value = valueEntry.WeakValues[i];
                }
                catch (Exception)
                {
                    // Per-target values come from project getters too; an unreadable one is recorded as missing.
                    value = null;
                }

                if (managedTypes != null)
                {
                    managedTypes[i] = ManagedTypeName(value);
                }

                if (counts != null)
                {
                    counts[i] = value is ICollection collection ? collection.Count : -1;
                }
            }

            record.targetManagedTypes = managedTypes;
            record.targetCounts = counts;
        }

        private static string ValueState(IPropertyValueEntry valueEntry)
        {
            string name = valueEntry.ValueState.ToString();
            return name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);
        }

        private static string ManagedTypeName(object value)
        {
            return value != null ? TypeNames.Format(value.GetType()) : "null";
        }

        private static string Kind(InspectorProperty property)
        {
            switch (property.Info.PropertyType)
            {
                case PropertyType.Group:
                    return GoldenMasterKinds.Group;
                case PropertyType.Method:
                    return GoldenMasterKinds.Method;
            }

            Type valueType = property.ValueEntry?.BaseValueType;
            if (valueType == null)
            {
                return GoldenMasterKinds.Value;
            }

            if (IsManagedReference(property, valueType))
            {
                return GoldenMasterKinds.ManagedReference;
            }

            if (valueType.IsArray || InspectorFeatureScanner.GetCollectionElementType(valueType) != null)
            {
                return GoldenMasterKinds.List;
            }

            if (typeof(Object).IsAssignableFrom(valueType) && property.GetAttribute<OdinInlineEditor>() != null)
            {
                return GoldenMasterKinds.InlineEditor;
            }

            return GoldenMasterKinds.Value;
        }

        private static bool IsComposite(InspectorProperty property)
        {
            Type valueType = property.ValueEntry?.BaseValueType;
            return Kind(property) == GoldenMasterKinds.Value && property.Children.Count > 0 && valueType != null &&
                !(valueType.IsValueType && valueType.Assembly.GetName().Name.StartsWith("UnityEngine", StringComparison.Ordinal));
        }

        private static bool IsManagedReference(InspectorProperty property, Type valueType)
        {
            string unityPath = property.UnityPropertyPath;
            if (valueType.IsValueType || typeof(Object).IsAssignableFrom(valueType) || string.IsNullOrEmpty(unityPath) ||
                property.Tree.UnitySerializedObject == null)
            {
                return false;
            }

            SerializedProperty serializedProperty = property.Tree.UnitySerializedObject.FindProperty(unityPath);
            return serializedProperty != null && serializedProperty.propertyType == SerializedPropertyType.ManagedReference;
        }

        /// <summary>The normalized path of the nearest member that owns <paramref name="property"/>; empty at the root.</summary>
        private static string MemberPath(InspectorProperty property)
        {
            PropertyTree tree = property?.Tree;
            for (InspectorProperty current = property; current != null; current = current.Parent)
            {
                if (current == tree.RootProperty)
                {
                    break;
                }

                if (current.Info.PropertyType != PropertyType.Group)
                {
                    return GoldenMasterFormat.NormalizeOdinPath(current.Path, current.Info.PropertyType == PropertyType.Method);
                }
            }

            return string.Empty;
        }

        private static string GroupKind(OdinPropertyGroup group)
        {
            if (group == null)
            {
                return null;
            }

            string name = InspectorFeatureScanner.ShortAttributeName(group.GetType());
            return name.EndsWith("Group", StringComparison.Ordinal) ? name.Substring(0, name.Length - "Group".Length) : name;
        }

        private static string[] AttributeNames(InspectorProperty property)
        {
            List<string> names = new List<string>();
            foreach (Attribute attribute in property.Attributes)
            {
                names.Add(InspectorFeatureScanner.ShortAttributeName(attribute.GetType()));
            }

            return names.ToArray();
        }

        private static object ReadValue(IPropertyValueEntry valueEntry, out string text)
        {
            try
            {
                object value = valueEntry.WeakSmartValue;
                text = GoldenMasterFormat.FormatValue(value);
                return value;
            }
            catch (Exception exception)
            {
                // [ShowInInspector] getters are project code and may throw; the value is informational only.
                text = $"<{exception.GetType().Name}>";
                return null;
            }
        }

        private static InspectorProperty FindFirst(PropertyTree tree, Func<InspectorProperty, bool> predicate)
        {
            PropertyChildren roots = tree.RootProperty.Children;
            for (int i = 0; i < roots.Count; i++)
            {
                InspectorProperty found = FindFirst(roots[i], predicate);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static InspectorProperty FindFirst(InspectorProperty property, Func<InspectorProperty, bool> predicate)
        {
            if (!IsDrawn(property))
            {
                return null;
            }

            if (predicate(property))
            {
                return property;
            }

            PropertyChildren children = property.Children;
            for (int i = 0; i < children.Count; i++)
            {
                InspectorProperty found = FindFirst(children[i], predicate);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        /// <summary>
        /// Odin offers "Paste Element" only while the clipboard holds a compatible value (Decisions.md, Q33). It is left out so a
        /// dump does not depend on what the person running it last copied.
        /// </summary>
        private static string[] WithoutClipboardItems(string[] items)
        {
            List<string> kept = new List<string>(items.Length);
            foreach (string item in items)
            {
                if (!item.StartsWith(ClipboardItem, StringComparison.Ordinal))
                {
                    kept.Add(item);
                }
            }

            return kept.ToArray();
        }

        private static void AddMenu(GoldenMasterEntry entry, string role, InspectorProperty property, HashSet<string> capturedRoles)
        {
            if (property == null || capturedRoles.Contains(role))
            {
                return;
            }

            GenericMenu menu = new GenericMenu();
            string[] items;
            try
            {
                property.PopulateGenericMenu(menu);
                items = WithoutClipboardItems(GenericMenuReader.ReadItems(menu));
            }
            catch (Exception exception)
            {
                // Menu population runs Odin and project context-menu code; a failure only loses this observation.
                items = new[] { $"<{exception.GetType().Name}>" };
            }

            capturedRoles.Add(role);
            entry.contextMenus.Add(new GoldenMasterContextMenu
            {
                role = role,
                path = GoldenMasterFormat.NormalizeOdinPath(property.Path, property.Info.PropertyType == PropertyType.Method),
                items = items
            });
        }
    }
}