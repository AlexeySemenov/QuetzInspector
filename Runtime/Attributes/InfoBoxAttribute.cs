using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Shows a message box above the member.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    [DontApplyToListElements]
    public sealed class InfoBoxAttribute : Attribute
    {
        public string Message;
        public InfoMessageType InfoMessageType;
        public string VisibleIf;

        public InfoBoxAttribute(string message, InfoMessageType infoMessageType = InfoMessageType.Info, string visibleIfMemberName = null)
        {
            Message = message;
            InfoMessageType = infoMessageType;
            VisibleIf = visibleIfMemberName;
        }
    }
}