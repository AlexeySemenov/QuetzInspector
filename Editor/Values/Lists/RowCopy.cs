using System.Collections.Generic;
using PD.QuetzInspector.Editor.Values.ManagedReferences;
using UnityEditor;

namespace PD.QuetzInspector.Editor.Values.Lists
{
    /// <summary>
    /// The copy a moved or copied row arrives as (Decisions.md, K38): written whole (ManagedReferenceCloner.TryCopy), then compared with the row
    /// value by value, so a row is never deleted for a copy that lost something.
    /// </summary>
    internal static class RowCopy
    {
        /// <summary>
        /// Copies the property at <paramref name="sourcePath"/> over the one at <paramref name="slotPath"/>; nothing is applied. With
        /// <paramref name="keepInstances"/> (one object) its managed references stay the same instances, else they are new ones that share among
        /// themselves what the row's share. False with a reason when the two are not the same afterwards.
        /// </summary>
        public static bool TryCopy(SerializedObject from, string sourcePath, SerializedObject to, string slotPath, bool keepInstances, out string fault)
        {
            SerializedProperty source = from.FindProperty(sourcePath);
            SerializedProperty slot = to.FindProperty(slotPath);
            if (source == null || slot == null)
            {
                fault = "no property at " + (source == null ? sourcePath : slotPath);
                return false;
            }

            if (!ManagedReferenceCloner.TryCopy(source, slot, keepInstances, out fault))
            {
                return false;
            }

            string difference = Difference(from.FindProperty(sourcePath), to.FindProperty(slotPath), keepInstances);
            fault = difference == null ? null : "the copy differs at " + difference;
            return difference == null;
        }

        /// <summary>The first place where the copy is not the same as the source; null when there is none.</summary>
        private static string Difference(SerializedProperty source, SerializedProperty copy, bool keepInstances)
        {
            SerializedProperty one = source.Copy();
            SerializedProperty other = copy.Copy();
            SerializedProperty end = source.GetEndProperty(true);
            SerializedProperty otherEnd = copy.GetEndProperty(true);
            Dictionary<long, long> copies = new Dictionary<long, long>();
            HashSet<long> taken = new HashSet<long>();
            bool enter = true;
            bool root = true;
            while (true)
            {
                if (one.propertyType != other.propertyType || !root && one.name != other.name)
                {
                    return one.propertyPath;
                }

                root = false;
                switch (one.propertyType)
                {
                    case SerializedPropertyType.ManagedReference:
                        if (!SameReference(one, other, keepInstances, copies, taken, out enter))
                        {
                            return one.propertyPath;
                        }

                        break;
                    case SerializedPropertyType.Generic:
                    case SerializedPropertyType.ExposedReference:
                        // Its children are compared, an array's size among them.
                        enter = true;
                        break;
                    default:
                        if (!SameValue(one, other))
                        {
                            return one.propertyPath;
                        }

                        enter = false;
                        break;
                }

                bool more = one.Next(enter) && !SerializedProperty.EqualContents(one, end);
                bool otherMore = other.Next(enter) && !SerializedProperty.EqualContents(other, otherEnd);
                if (more != otherMore)
                {
                    return source.propertyPath + " (its shape)";
                }

                if (!more)
                {
                    return null;
                }
            }
        }

        /// <summary>
        /// Two equal values. Between a component and an asset DataEquals says false for equal values one way round and true the other way, so both are
        /// asked; the hash, which depends on the value alone, has to agree.
        /// </summary>
        private static bool SameValue(SerializedProperty one, SerializedProperty other)
        {
            return one.contentHash == other.contentHash && (SerializedProperty.DataEquals(one, other) || SerializedProperty.DataEquals(other, one));
        }

        /// <summary>
        /// Both null; or one type and, for a kept instance, one id, else a new id that stands for the same instance everywhere in the copy.
        /// <paramref name="enter"/> is true the first time a copied instance is met; a kept one is the same data on both sides, and Unity walks it
        /// differently where the row's list lies in it.
        /// </summary>
        private static bool SameReference(SerializedProperty one, SerializedProperty other, bool keepInstances, Dictionary<long, long> copies, HashSet<long> taken,
            out bool enter)
        {
            long id = one.managedReferenceId;
            long copy = other.managedReferenceId;
            enter = false;
            if (id < 0 || copy < 0)
            {
                return id == copy;
            }

            if (copies.TryGetValue(id, out long known))
            {
                return known == copy;
            }

            copies.Add(id, copy);
            enter = !keepInstances;
            return taken.Add(copy) && id == copy == keepInstances && one.managedReferenceFullTypename == other.managedReferenceFullTypename;
        }
    }
}