using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using PD.QuetzInspector.Editor.Resolvers;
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

        /// <summary>The type that declares the member, where its list functions are looked up.</summary>
        public Type DeclaringType;

        public bool IsCollection;
        public bool IsManagedReference;

        /// <summary>The member belongs to a MonoBehaviour, which a prefab instance or variant can hold.</summary>
        public bool OnComponent;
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

        // The attributes that decide whether a member is shown, and whether it can be edited: a member with several of one kind falls under D29.
        private static readonly Type[] visibility =
        {
            typeof(ShowIfAttribute), typeof(HideIfAttribute), typeof(HideInPlayModeAttribute), typeof(HideInEditorModeAttribute)
        };

        private static readonly Type[] enabling =
        {
            typeof(EnableIfAttribute), typeof(DisableIfAttribute), typeof(DisableInPlayModeAttribute), typeof(DisableInEditorModeAttribute)
        };

        // Mirrors the departure tables of Documentation~/Decisions.md, section "Departures from Odin"; keep the two in step. Each rule
        // names the attribute whose drawing departs from Odin and, where the document narrows it, the condition. Departures that no
        // attribute selects are not listed per member: A2 and A4 (every object field), D3 (every list), D19 (every list: a dragged row goes only
        // to a list of the same kind and type, and both lists must be in inspectors Quetz draws), D6 (types with only a UI Toolkit drawer), D7
        // and D20's vector presets (context menus), D11 (every LayerMask), D17 (an empty array whose instance another member shares: a value),
        // D21 (a row whose content is wider than the inspector: a layout) and D26 (residuals of 1 to 3 px: a layout). A6 and D29 are
        // decided in Collect.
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
            new Rule(typeof(DisableInPlayModeAttribute), "DisableInPlayMode on a managed reference", (attribute, facts) => facts.IsManagedReference, "D4"),
            new Rule(typeof(DisableInEditorModeAttribute), "DisableInEditorMode on a managed reference", (attribute, facts) => facts.IsManagedReference, "D4"),
            new Rule(typeof(RequiredAttribute), "Required", null, "D5"),
            new Rule(typeof(ValidateInputAttribute), "ValidateInput", null, "D5"),
            new Rule(typeof(InlineEditorAttribute), "InlineEditor, CompletelyHidden list",
                (attribute, facts) => facts.IsCollection && ((InlineEditorAttribute)attribute).ObjectFieldMode == InlineEditorObjectFieldModes.CompletelyHidden,
                "D8"),
            new Rule(typeof(ListDrawerSettingsAttribute), "CustomAddFunction returning the element",
                (attribute, facts) => AddFunctionReturns((ListDrawerSettingsAttribute)attribute, facts) == true, "D9"),
            new Rule(typeof(EnumToggleButtonsAttribute), "EnumToggleButtons", null, "D10"),
            new Rule(typeof(HeaderAttribute), "Header over [Min] or a curve",
                (attribute, facts) => HasOwn(facts, typeof(MinAttribute)) || facts.ValueType == typeof(AnimationCurve), "D13"),
            new Rule(typeof(HorizontalGroupAttribute), "HorizontalGroup margins", (attribute, facts) => HasMargins((HorizontalGroupAttribute)attribute), "D14"),
            new Rule(typeof(MinMaxSliderAttribute), "MinMaxSlider", null, "D15"),
            new Rule(typeof(InlinePropertyAttribute), "InlineProperty over columns", (attribute, facts) => HasColumns(facts), "D16"),
            new Rule(typeof(SerializeReference), "SerializeReference", (attribute, facts) => HoldsManagedReference(facts), "D18"),
            new Rule(typeof(SerializeReference), "SerializeReference on a list",
                (attribute, facts) => facts.IsCollection && HoldsManagedReference(facts), "D20"),
            new Rule(typeof(ListDrawerSettingsAttribute), "void CustomAddFunction",
                (attribute, facts) => AddFunctionReturns((ListDrawerSettingsAttribute)attribute, facts) == false, "D22", "D23", "D28"),
            new Rule(typeof(ListDrawerSettingsAttribute), "CustomRemoveElementFunction",
                (attribute, facts) => !string.IsNullOrEmpty(((ListDrawerSettingsAttribute)attribute).CustomRemoveElementFunction), "D22", "D23"),
            new Rule(typeof(TableListAttribute), "TableList of elements without members",
                (attribute, facts) => HasMemberlessElements(facts), "D24"),
            new Rule(typeof(SerializeReference), "SerializeReference on a MonoBehaviour",
                (attribute, facts) => facts.OnComponent && HoldsManagedReference(facts), "D25")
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
            "D4", "A managed-reference foldout stays clickable under every attribute that disables it.",
            "D5", "Validation runs on every selected object and shows the first failing object's message.",
            "D8", "A null element in a CompletelyHidden inline-editor list gets a visible object-field row.",
            "D9", "A returning CustomAddFunction runs once on each selected object's own instance.",
            "D10", "With several objects selected, EnumToggleButtons show Unity's mixed state.",
            "D13", "A Header above a [Min] field or an AnimationCurve is drawn once.",
            "D14", "HorizontalGroup's MarginLeft and MarginRight are ignored.",
            "D15", "MinMaxSlider is Unity's slider: dragging the bar between the thumbs moves both.",
            "D16", "An InlineProperty over a HorizontalGroup of several columns stays inside the inspector.",
            "D18", "A managed reference whose type is missing is shown as Missing, with a warning box naming the type; nothing is written and the type picker stays.",
            "D20", "Not carried over: Change Type on the header of a list of managed references, and the vector presets in a row's menu.",
            "D22", "Quetz records no undo step of its own around a void CustomAddFunction or a CustomRemoveElementFunction; the project's function owns the change.",
            "D23", "A list with a void CustomAddFunction or a CustomRemoveElementFunction refuses drops and Paste Element, Clear Collection runs the remove function for each element, and its rows offer no Unity array-element menu items.",
            "D24", "A TableList row of an element without members (an object, a string, a number) shows the element's value.",
            "D25", "Inside a managed reference of a prefab instance or variant, overridden members keep Unity's bold label, blue bar and Revert.",
            "D28", "A void CustomAddFunction runs once on each selected object's own instance.",
            "D29", "Several conditions of one kind on a member all count, in any order: any of them can hide or disable it."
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

            if (HasSeveral(facts, visibility))
            {
                hits.Add(new ActivationDepartureHit("D29", "several visibility conditions"));
            }

            if (HasSeveral(facts, enabling))
            {
                hits.Add(new ActivationDepartureHit("D29", "several enabling conditions"));
            }
        }

        /// <summary>"D1, D5" and "D1, D5: MinValue; D18: SerializeReference", in the order of the document.</summary>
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

        /// <summary>Whether the member, or its declared type, carries more than one attribute of <paramref name="kind"/>.</summary>
        private static bool HasSeveral(ActivationMemberFacts facts, Type[] kind)
        {
            return CountOf(facts.Own, kind) + CountOf(facts.OfValueType, kind) > 1;
        }

        private static int CountOf(Attribute[] attributes, Type[] types)
        {
            int count = 0;
            foreach (Attribute attribute in attributes)
            {
                if (Array.IndexOf(types, attribute.GetType()) >= 0)
                {
                    count++;
                }
            }

            return count;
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

        /// <summary>
        /// Whether the list's CustomAddFunction returns the element (D9) or adds it itself (void, Decisions.md K28); null when the setting is
        /// empty or names no method on the declaring type. The lookup is the one the list drawer makes.
        /// </summary>
        private static bool? AddFunctionReturns(ListDrawerSettingsAttribute settings, ActivationMemberFacts facts)
        {
            MethodInfo[] found = MemberResolver.FindMethods(facts.DeclaringType, settings.CustomAddFunction);
            return found.Length == 0 ? (bool?)null : found[0].ReturnType != typeof(void);
        }

        /// <summary>Whether the member holds a managed reference: [SerializeReference] on a class or interface that is not a Unity object.</summary>
        private static bool HoldsManagedReference(ActivationMemberFacts facts)
        {
            Type type = facts.ValueType == null ? null : InspectorFeatureScanner.GetCollectionElementType(facts.ValueType) ?? facts.ValueType;
            return type != null && !type.IsValueType && type != typeof(string) && !typeof(UnityEngine.Object).IsAssignableFrom(type);
        }

        /// <summary>Whether a table's elements have no members to make columns of: Unity objects, strings, numbers and enums.</summary>
        private static bool HasMemberlessElements(ActivationMemberFacts facts)
        {
            Type element = facts.ValueType == null ? null : InspectorFeatureScanner.GetCollectionElementType(facts.ValueType);
            return element != null && (typeof(UnityEngine.Object).IsAssignableFrom(element) || element == typeof(string) || element.IsPrimitive || element.IsEnum);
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