using System;

namespace PD.QuetzInspector
{
    /// <summary>Marks an inspector attribute that applies to a list itself and never to its elements.</summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
    public sealed class DontApplyToListElementsAttribute : Attribute
    {
    }
}