using System;
using System.Text;

namespace PD.QuetzInspector.Editor.Utilities
{
    /// <summary>Stable, assembly-free type names for reports and dumps.</summary>
    internal static class TypeNames
    {
        public static string Format(Type type)
        {
            if (type == null)
            {
                return string.Empty;
            }

            StringBuilder builder = new StringBuilder();
            Append(builder, type);
            return builder.ToString();
        }

        private static void Append(StringBuilder builder, Type type)
        {
            if (type.IsArray)
            {
                Append(builder, type.GetElementType());
                builder.Append('[').Append(',', type.GetArrayRank() - 1).Append(']');
                return;
            }

            if (type.IsGenericParameter)
            {
                builder.Append(type.Name);
                return;
            }

            if (type.IsNested)
            {
                Append(builder, type.DeclaringType);
                builder.Append('+');
            }
            else if (!string.IsNullOrEmpty(type.Namespace))
            {
                builder.Append(type.Namespace).Append('.');
            }

            string name = type.Name;
            int tick = name.IndexOf('`');
            builder.Append(tick >= 0 ? name.Substring(0, tick) : name);
            if (!type.IsGenericType)
            {
                return;
            }

            Type[] arguments = type.GetGenericArguments();
            int inherited = type.IsNested && type.DeclaringType.IsGenericType ? type.DeclaringType.GetGenericArguments().Length : 0;
            if (arguments.Length <= inherited)
            {
                return;
            }

            builder.Append('<');
            for (int i = inherited; i < arguments.Length; i++)
            {
                if (i > inherited)
                {
                    builder.Append(',');
                }

                Append(builder, arguments[i]);
            }

            builder.Append('>');
        }
    }
}