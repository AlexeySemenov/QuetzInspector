using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;

namespace PD.QuetzInspector.Editor.Values.Lists
{
    /// <summary>
    /// Property paths around a row that changes its list (Decisions.md, K38): an insert or a delete shifts the index of every path that goes through
    /// a later element of that list. The data of a managed reference can be reached by several paths, so a list is known by the nearest
    /// reference that holds it (its id, or the object itself) and the path from there, and a path is compared from each reference on its way.
    /// </summary>
    internal static class RowPaths
    {
        private const string Data = ".Array.data[";
        private const long ObjectItself = long.MinValue;

        public static string Element(string listPath, int index)
        {
            return listPath + Data + index.ToString(CultureInfo.InvariantCulture) + "]";
        }

        /// <summary>The path of the list an element's path ends in.</summary>
        public static string ListOf(string elementPath)
        {
            return elementPath.Substring(0, elementPath.LastIndexOf(Data, StringComparison.Ordinal));
        }

        /// <summary>Whether two paths of one object lead to the same list.</summary>
        public static bool SameList(SerializedObject owner, string one, string other)
        {
            if (string.Equals(one, other, StringComparison.Ordinal))
            {
                return true;
            }

            Root first = Nearest(owner, one);
            Root second = Nearest(owner, other);
            return first.Id == second.Id && string.Equals(one.Substring(first.Start), other.Substring(second.Start), StringComparison.Ordinal);
        }

        /// <summary>
        /// Whether <paramref name="path"/> lies in element <paramref name="index"/> of the list at <paramref name="listPath"/>: it goes through the
        /// element, or through a managed reference the element holds (<paramref name="held"/>).
        /// </summary>
        public static bool IsInside(SerializedObject owner, string path, string listPath, int index, HashSet<long> held)
        {
            List<Root> roots = Roots(owner, path);
            string token = Token(owner, listPath, out long home);
            foreach (Root root in roots)
            {
                if (held.Contains(root.Id) || root.Id == home && TryIndex(path, root.Start, token, out int at, out _) && at == index)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary><paramref name="path"/> after an element is inserted at <paramref name="index"/> of the list; call it before the insert.</summary>
        public static string AfterInsert(SerializedObject owner, string path, string listPath, int index)
        {
            return Shift(owner, path, listPath, index, 1);
        }

        /// <summary><paramref name="path"/> after element <paramref name="index"/> of the list is deleted; call it before the delete.</summary>
        public static string AfterDelete(SerializedObject owner, string path, string listPath, int index)
        {
            return Shift(owner, path, listPath, index + 1, -1);
        }

        private static string Shift(SerializedObject owner, string path, string listPath, int first, int by)
        {
            List<Root> roots = Roots(owner, path);
            string token = Token(owner, listPath, out long home);

            // From the end: a changed index moves only what follows it.
            for (int i = roots.Count - 1; i >= 0; i--)
            {
                Root root = roots[i];
                if (root.Id == home && TryIndex(path, root.Start, token, out int at, out int close) && at >= first)
                {
                    path = path.Substring(0, root.Start) + token + (at + by).ToString(CultureInfo.InvariantCulture) + path.Substring(close);
                }
            }

            return path;
        }

        /// <summary>The start of every element path of the list from its nearest reference, whose id is <paramref name="home"/>.</summary>
        private static string Token(SerializedObject owner, string listPath, out long home)
        {
            Root root = Nearest(owner, listPath);
            home = root.Id;
            return listPath.Substring(root.Start) + Data;
        }

        private static bool TryIndex(string path, int start, string token, out int index, out int close)
        {
            index = -1;
            close = -1;
            if (string.CompareOrdinal(path, start, token, 0, token.Length) != 0)
            {
                return false;
            }

            int digits = start + token.Length;
            close = path.IndexOf(']', digits);
            return close > digits && int.TryParse(path.Substring(digits, close - digits), NumberStyles.Integer, CultureInfo.InvariantCulture, out index);
        }

        private static Root Nearest(SerializedObject owner, string path)
        {
            List<Root> roots = Roots(owner, path);
            return roots[roots.Count - 1];
        }

        /// <summary>Where data begins on the way down <paramref name="path"/>: the object itself, then every managed reference above its last step.</summary>
        private static List<Root> Roots(SerializedObject owner, string path)
        {
            List<Root> roots = new List<Root> { new Root(ObjectItself, 0) };
            for (int dot = path.IndexOf('.'); dot >= 0; dot = path.IndexOf('.', dot + 1))
            {
                SerializedProperty holder = owner.FindProperty(path.Substring(0, dot));
                if (holder != null && holder.propertyType == SerializedPropertyType.ManagedReference)
                {
                    roots.Add(new Root(holder.managedReferenceId, dot + 1));
                }
            }

            return roots;
        }

        /// <summary>A place in a path where the data of a managed reference, or of the object, begins.</summary>
        private readonly struct Root
        {
            public readonly long Id;
            public readonly int Start;

            public Root(long id, int start)
            {
                Id = id;
                Start = start;
            }
        }
    }
}