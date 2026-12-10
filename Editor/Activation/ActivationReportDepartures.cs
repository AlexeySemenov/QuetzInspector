using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using PD.QuetzInspector.Editor.Unity;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Activation
{
    /// <summary>What the departure rules read about one member Quetz draws.</summary>
    internal sealed class ActivationMemberFacts
    {
        /// <summary>The member's own attributes.</summary>
        public Attribute[] Own = Array.Empty<Attribute>();

        /// <summary>The class-level attributes of the member's declared type, which Quetz applies to the member as well.</summary>
        public Attribute[] OfValueType = Array.Empty<Attribute>();

        /// <summary>The declared type; null for a method.</summary>
        public Type ValueType;

        public bool IsCollection;
        public bool IsManagedReference;

        /// <summary>The member belongs to an element of a list or an array.</summary>
        public bool InsideCollection;
    }

    /// <summary>
    /// Maps the attributes on a member to the documented departures from Odin that change how the member is drawn.
    /// </summary>
    internal static class ActivationReportDepartures
    {
        private static readonly Type[] messageAttributes =
        {
            typeof(InfoBoxAttribute), typeof(RequiredAttribute), typeof(ValidateInputAttribute), typeof(MinValueAttribute), typeof(MaxValueAttribute),
            typeof(AssetsOnlyAttribute), typeof(MinMaxSliderAttribute)
        };

        // Attributes on a list field that Odin keeps on the list itself although they carry no [DontApplyToListElements].
        private static readonly Type[] listOnlyAttributes =
        {
            typeof(ShowInInspectorAttribute), typeof(PropertyOrderAttribute), typeof(ReadOnlyAttribute), typeof(ListDrawerSettingsAttribute),
            typeof(TableListAttribute), typeof(SearchableAttribute), typeof(InlineEditorAttribute), typeof(DoNotDrawAsReferenceAttribute)
        };

        // Mirrors the departure tables of Documentation~/Decisions.md, section "Departures from Odin"; keep the two in step. Each rule
        // names the attribute whose drawing departs from Odin and, where the document narrows it, the condition. Departures that no
        // attribute selects are not listed per member: A2 and A4 (every object field), D3 (every list), D6 (types with only a UI
        // Toolkit drawer), D7 (context menus) and D11 (every LayerMask). A6 and the D12 cases for list elements are decided in Collect.
        private static readonly Rule[] rules =
        {
            new Rule(typeof(ShowIfAttribute), "ShowIf", (attribute, facts) => ((ShowIfAttribute)attribute).Animate, "A1"),
            new Rule(typeof(HideIfAttribute), "HideIf", (attribute, facts) => ((HideIfAttribute)attribute).Animate, "A1"),
            new Rule(typeof(InlineEditorAttribute), "InlineEditor, Boxed",
                (attribute, facts) => ((InlineEditorAttribute)attribute).ObjectFieldMode == InlineEditorObjectFieldModes.Boxed, "A1"),
            new Rule(typeof(OnValueChangedAttribute), "OnValueChanged, InvokeOnUndoRedo",
                (attribute, facts) => ((OnValueChangedAttribute)attribute).InvokeOnUndoRedo, "A3"),
            new Rule(typeof(OnValueChangedAttribute), "OnValueChanged", null, "A5"),
            new Rule(typeof(MinValueAttribute), "MinValue", null, "D1", "D5"),
            new Rule(typeof(MaxValueAttribute), "MaxValue", null, "D1"),
            new Rule(typeof(DelayedPropertyAttribute), "DelayedProperty", null, "D2"),
            new Rule(typeof(EnableIfAttribute), "EnableIf on a managed reference", (attribute, facts) => facts.IsManagedReference, "D4"),
            new Rule(typeof(DisableIfAttribute), "DisableIf on a managed reference", (attribute, facts) => facts.IsManagedReference, "D4"),
            new Rule(typeof(RequiredAttribute), "Required", null, "D5"),
            new Rule(typeof(ValidateInputAttribute), "ValidateInput", null, "D5"),
            new Rule(typeof(InlineEditorAttribute), "InlineEditor, CompletelyHidden list",
                (attribute, facts) => facts.IsCollection && ((InlineEditorAttribute)attribute).ObjectFieldMode == InlineEditorObjectFieldModes.CompletelyHidden,
                "D8"),
            new Rule(typeof(ListDrawerSettingsAttribute), "CustomAddFunction",
                (attribute, facts) => !string.IsNullOrEmpty(((ListDrawerSettingsAttribute)attribute).CustomAddFunction), "D9"),
            new Rule(typeof(EnumToggleButtonsAttribute), "EnumToggleButtons", null, "D10"),
            new Rule(typeof(ListDrawerSettingsAttribute), "ListDrawerSettings", null, "D12"),
            new Rule(typeof(TableListAttribute), "TableList", null, "D12"),
            new Rule(typeof(SearchableAttribute), "Searchable on a list", (attribute, facts) => facts.IsCollection, "D12"),
            new Rule(typeof(InlineEditorAttribute), "InlineEditor", null, "D12"),
            new Rule(typeof(SerializeReference), "SerializeReference", null, "D12"),
            new Rule(typeof(HeaderAttribute), "Header over [Min] or a curve",
                (attribute, facts) => HasOwn(facts, typeof(MinAttribute)) || facts.ValueType == typeof(AnimationCurve), "D13"),
            new Rule(typeof(HorizontalGroupAttribute), "HorizontalGroup margins", (attribute, facts) => HasMargins((HorizontalGroupAttribute)attribute), "D14"),
            new Rule(typeof(MinMaxSliderAttribute), "MinMaxSlider", null, "D15"),
            new Rule(typeof(InlinePropertyAttribute), "InlineProperty over columns", (attribute, facts) => HasColumns(facts), "D16")
        };

        // The "Quetz" column of the same tables, shortened; the order is the document's.
        private static readonly string[] legend =
        {
            "A1", "No show/hide or foldout animation.",
            "A3", "InvokeOnUndoRedo handlers fire only when their own value changed.",
            "A5", "OnValueChanged runs in the same GUI event, right after the change is applied.",
            "A6", "On a field with both a Unity decorator and a Unity attribute drawer, Quetz's messages are drawn above the decorator.",
            "D1", "An edited value is clamped to MinValue and MaxValue every time; on a vector only the edited component.",
            "D2", "DelayedProperty commits on Enter and on focus loss.",
            "D4", "A managed-reference foldout stays clickable under a false EnableIf.",
            "D5", "Validation runs on every selected object and shows the first failing object's message.",
            "D8", "A null element in a CompletelyHidden inline-editor list gets a visible object-field row.",
            "D9", "A returning CustomAddFunction runs once on each selected object's own instance.",
            "D10", "With several objects selected, EnumToggleButtons show Unity's mixed state.",
            "D12", "For now, lists, arrays, managed references and InlineEditor members are drawn by Unity's property field; attributes on their elements do not apply yet.",
            "D13", "A Header above a [Min] field or an AnimationCurve is drawn once.",
            "D14", "HorizontalGroup's MarginLeft and MarginRight are ignored.",
            "D15", "MinMaxSlider is Unity's slider: dragging the bar between the thumbs moves both.",
            "D16", "An InlineProperty over a HorizontalGroup of several columns stays inside the inspector."
        };

        private const BindingFlags DeclaredMembers = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
            BindingFlags.NonPublic;

        private static readonly Dictionary<Type, bool> columns = new Dictionary<Type, bool>();

        /// <summary>Forgets what the previous scan learnt about types.</summary>
        public static void Reset()
        {
            columns.Clear();
        }

        /// <summary>Adds the departures the member falls under; call it only for a member Quetz draws.</summary>
        public static void Collect(ActivationMemberFacts facts, List<ActivationDepartureHit> hits)
        {
            foreach (Rule rule in rules)
            {
                if (Matches(facts.Own, rule, facts) || Matches(facts.OfValueType, rule, facts))
                {
                    foreach (string id in rule.Ids)
                    {
                        hits.Add(new ActivationDepartureHit(id, rule.Trigger));
                    }
                }
            }

            if (HasAny(facts.Own, messageAttributes) && HasUnityDecoratorAndDrawer(facts.Own))
            {
                hits.Add(new ActivationDepartureHit("A6", "messages beside a Unity decorator and attribute drawer"));
            }

            if (facts.InsideCollection)
            {
                hits.Add(new ActivationDepartureHit("D12", "inside a list element"));
            }

            if (facts.IsCollection)
            {
                string elementAttributes = ElementAttributes(facts.Own);
                if (elementAttributes != null)
                {
                    hits.Add(new ActivationDepartureHit("D12", elementAttributes + " on the elements"));
                }
            }
        }

        /// <summary>"D1, D5" and "D1, D5: MinValue; D12: inside a list element", in the order of the document.</summary>
        public static void Summarize(List<ActivationDepartureHit> hits, out string ids, out string text)
        {
            StringBuilder idText = new StringBuilder();
            StringBuilder fullText = new StringBuilder();
            for (int i = 0; i < legend.Length; i += 2)
            {
                string id = legend[i];
                string triggers = Triggers(hits, id);
                if (triggers == null)
                {
                    continue;
                }

                if (idText.Length > 0)
                {
                    idText.Append(", ");
                    fullText.Append("; ");
                }

                idText.Append(id);
                fullText.Append(id).Append(": ").Append(triggers);
            }

            ids = idText.ToString();
            text = fullText.ToString();
        }

        /// <summary>One line per departure: the id, what selects it, and what Quetz does.</summary>
        public static string Describe(List<ActivationDepartureHit> hits)
        {
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < legend.Length; i += 2)
            {
                string triggers = Triggers(hits, legend[i]);
                if (triggers == null)
                {
                    continue;
                }

                if (text.Length > 0)
                {
                    text.Append('\n');
                }

                text.Append(legend[i]).Append(" (").Append(triggers).Append("): ").Append(legend[i + 1]);
            }

            return text.ToString();
        }

        /// <summary>The ids in the document's order with what Quetz does, for those <paramref name="used"/> contains.</summary>
        public static List<KeyValuePair<string, string>> Legend(ICollection<string> used)
        {
            List<KeyValuePair<string, string>> entries = new List<KeyValuePair<string, string>>();
            for (int i = 0; i < legend.Length; i += 2)
            {
                if (used.Contains(legend[i]))
                {
                    entries.Add(new KeyValuePair<string, string>(legend[i], legend[i + 1]));
                }
            }

            return entries;
        }

        private static string Triggers(List<ActivationDepartureHit> hits, string id)
        {
            List<string> triggers = null;
            foreach (ActivationDepartureHit hit in hits)
            {
                if (hit.Id != id)
                {
                    continue;
                }

                triggers = triggers ?? new List<string>();
                if (!triggers.Contains(hit.Trigger))
                {
                    triggers.Add(hit.Trigger);
                }
            }

            return triggers == null ? null : string.Join(", ", triggers);
        }

        private static bool Matches(Attribute[] attributes, Rule rule, ActivationMemberFacts facts)
        {
            foreach (Attribute attribute in attributes)
            {
                if (rule.AttributeType.IsInstanceOfType(attribute) && (rule.Applies == null || rule.Applies(attribute, facts)))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasOwn(ActivationMemberFacts facts, Type attributeType)
        {
            foreach (Attribute attribute in facts.Own)
            {
                if (attributeType.IsInstanceOfType(attribute))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasAny(Attribute[] attributes, Type[] types)
        {
            foreach (Attribute attribute in attributes)
            {
                foreach (Type type in types)
                {
                    if (type.IsInstanceOfType(attribute))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool HasMargins(HorizontalGroupAttribute group)
        {
            return group.MarginLeft != 0f || group.MarginRight != 0f;
        }

        private static bool HasUnityDecoratorAndDrawer(Attribute[] attributes)
        {
            bool decorator = false;
            bool drawer = false;
            foreach (Attribute attribute in attributes)
            {
                if (!(attribute is PropertyAttribute))
                {
                    continue;
                }

                Type drawerType = PublicDrawerRegistry.FindDrawerType(attribute.GetType());
                if (drawerType == null)
                {
                    continue;
                }

                decorator |= typeof(DecoratorDrawer).IsAssignableFrom(drawerType);
                drawer |= typeof(PropertyDrawer).IsAssignableFrom(drawerType);
            }

            return decorator && drawer;
        }

        /// <summary>The package attributes on a list field that Odin passes on to its elements, or null.</summary>
        private static string ElementAttributes(Attribute[] attributes)
        {
            Assembly runtime = typeof(ShowIfAttribute).Assembly;
            List<string> names = null;
            foreach (Attribute attribute in attributes)
            {
                Type type = attribute.GetType();
                if (type.Assembly != runtime || attribute is PropertyGroupAttribute || type.IsDefined(typeof(DontApplyToListElementsAttribute), true) ||
                    IsListOnly(type))
                {
                    continue;
                }

                names = names ?? new List<string>();
                names.Add(InspectorFeatureScanner.ShortAttributeName(type));
            }

            return names == null ? null : string.Join(", ", names);
        }

        private static bool IsListOnly(Type attributeType)
        {
            foreach (Type type in listOnlyAttributes)
            {
                if (type.IsAssignableFrom(attributeType))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether the member's value type lays out a HorizontalGroup of two or more members.</summary>
        private static bool HasColumns(ActivationMemberFacts facts)
        {
            Type type = facts.ValueType == null ? null : InspectorFeatureScanner.GetCollectionElementType(facts.ValueType) ?? facts.ValueType;
            if (type == null || type.IsPrimitive || type == typeof(string))
            {
                return false;
            }

            if (!columns.TryGetValue(type, out bool found))
            {
                found = CountGroupedMembers(type) >= 2;
                columns.Add(type, found);
            }

            return found;
        }

        private static int CountGroupedMembers(Type type)
        {
            int count = 0;
            for (Type level = type; level != null && level != typeof(object) && level != typeof(ValueType); level = level.BaseType)
            {
                MemberInfo[] members;
                try
                {
                    members = level.GetMembers(DeclaredMembers);
                }
                catch (Exception exception) when (exception is TypeLoadException || exception is ReflectionTypeLoadException)
                {
                    return count;
                }

                foreach (MemberInfo member in members)
                {
                    if ((member is FieldInfo || member is PropertyInfo || member is MethodInfo) && IsGrouped(member))
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        private static bool IsGrouped(MemberInfo member)
        {
            try
            {
                return member.IsDefined(typeof(HorizontalGroupAttribute), false);
            }
            catch (Exception exception) when (exception is TypeLoadException || exception is CustomAttributeFormatException)
            {
                return false;
            }
        }

        private sealed class Rule
        {
            public readonly Type AttributeType;
            public readonly string Trigger;
            public readonly Func<Attribute, ActivationMemberFacts, bool> Applies;
            public readonly string[] Ids;

            public Rule(Type attribute, string trigger, Func<Attribute, ActivationMemberFacts, bool> applies, params string[] ids)
            {
                AttributeType = attribute;
                Trigger = trigger;
                Applies = applies;
                Ids = ids;
            }
        }
    }
}