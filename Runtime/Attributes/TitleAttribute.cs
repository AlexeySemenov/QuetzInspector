using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws a bold title with an optional separator above the member.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    [DontApplyToListElements]
    public sealed class TitleAttribute : Attribute
    {
        public string Title;
        public string Subtitle;
        public TitleAlignments TitleAlignment;
        public bool HorizontalLine;
        public bool Bold;

        public TitleAttribute(string title, string subtitle = null, TitleAlignments titleAlignment = TitleAlignments.Left, bool horizontalLine = true, bool bold = true)
        {
            Title = title;
            Subtitle = subtitle;
            TitleAlignment = titleAlignment;
            HorizontalLine = horizontalLine;
            Bold = bold;
        }
    }
}