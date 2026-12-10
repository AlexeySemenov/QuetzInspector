using System.Collections.Generic;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>Decisions.md Q01: PropertyOrder, then field -> property -> method, then base type first, then declaration order.</summary>
    internal static class MemberOrdering
    {
        public static int Compare(MemberEntry a, MemberEntry b)
        {
            int result = a.Order.CompareTo(b.Order);
            if (result != 0)
            {
                return result;
            }

            result = ((int)a.Category).CompareTo((int)b.Category);
            if (result != 0)
            {
                return result;
            }

            result = a.InheritanceDepth.CompareTo(b.InheritanceDepth);
            return result != 0 ? result : a.DeclarationOrder.CompareTo(b.DeclarationOrder);
        }

        /// <summary>A stable insertion sort: equal members keep their input order.</summary>
        public static void StableSort<T>(List<T> items, System.Func<T, MemberEntry> entry)
        {
            for (int i = 1; i < items.Count; i++)
            {
                T item = items[i];
                MemberEntry key = entry(item);
                int j = i - 1;
                while (j >= 0 && Compare(entry(items[j]), key) > 0)
                {
                    items[j + 1] = items[j];
                    j--;
                }

                items[j + 1] = item;
            }
        }
    }
}