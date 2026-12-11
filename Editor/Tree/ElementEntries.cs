using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Activation;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>
    /// The member entry every element of a list shares, cached per list member for the domain. It is the list's member under the list's name,
    /// typed as the element type, with the list's attributes minus every type marked [DontApplyToListElements], TableList and
    /// ListDrawerSettings, then the element type's class-level attributes (Decisions.md, K33). Unity's Header, Space and Tooltip stay on it for
    /// the record; the decorator lane draws none of them on an element. Through it the element rules reach the elements: ReadOnly, MinValue,
    /// MaxValue, Required, AssetsOnly, InlineEditor, InlineProperty, HideReferenceObjectPicker, HideLabel, PreviewField and the value drawers.
    /// </summary>
    internal static class ElementEntries
    {
        private static readonly Dictionary<MemberEntry, MemberEntry> cache = new Dictionary<MemberEntry, MemberEntry>();
        private static readonly Dictionary<Type, bool> listOnly = new Dictionary<Type, bool>();

        /// <summary>The element entry of <paramref name="list"/>, whose declared type is <paramref name="collectionType"/>.</summary>
        public static MemberEntry For(MemberEntry list, Type collectionType)
        {
            if (cache.TryGetValue(list, out MemberEntry element))
            {
                return element;
            }

            Type elementType = collectionType != null ? InspectorFeatureScanner.GetCollectionElementType(collectionType) : null;
            List<Attribute> attributes = new List<Attribute>();
            foreach (Attribute attribute in list.Attributes)
            {
                if (!IsListOnly(attribute.GetType()))
                {
                    attributes.Add(attribute);
                }
            }

            if (elementType != null)
            {
                attributes.AddRange(TypeMembers.TypeAttributes(elementType));
            }

            element = new MemberEntry
            {
                Member = list.Member,
                Name = list.Name,
                Category = MemberCategory.Field,
                InheritanceDepth = list.InheritanceDepth,
                DeclarationOrder = list.DeclarationOrder,
                Order = 0f,
                Attributes = attributes.ToArray(),
                ValueType = elementType,
                IsUnitySerialized = list.IsUnitySerialized,
                NiceName = list.NiceName,
                IsElement = true,
                CollectionEntry = list
            };

            cache.Add(list, element);
            return element;
        }

        /// <summary>Attributes that stay on the list: those marked [DontApplyToListElements], TableList and ListDrawerSettings.</summary>
        private static bool IsListOnly(Type attributeType)
        {
            if (!listOnly.TryGetValue(attributeType, out bool only))
            {
                only = attributeType == typeof(TableListAttribute) || attributeType == typeof(ListDrawerSettingsAttribute) ||
                    attributeType.IsDefined(typeof(DontApplyToListElementsAttribute), true);
                listOnly.Add(attributeType, only);
            }

            return only;
        }
    }
}