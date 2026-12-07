using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Shows a message while the named method returns false for the value.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    [DontApplyToListElements]
    public sealed class ValidateInputAttribute : Attribute
    {
        public string Condition;
        public string DefaultMessage;
        public InfoMessageType MessageType;

        public ValidateInputAttribute(string condition, string defaultMessage = null, InfoMessageType messageType = InfoMessageType.Error)
        {
            Condition = condition;
            DefaultMessage = defaultMessage;
            MessageType = messageType;
        }
    }
}