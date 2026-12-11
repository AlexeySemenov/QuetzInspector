using System;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Lists
{
    /// <summary>
    /// The keyboard commands a list row ignores (Decisions.md, Q15): Duplicate, Delete, SoftDelete, Copy and Paste do nothing on a row, as in
    /// Odin. Unity acts on them itself, in EditorGUI.EndProperty and the next BeginProperty, for the property whose last control has the
    /// keyboard focus: it duplicates, deletes or pastes the array element, or the field inside it. So a row eats them before its first control
    /// is drawn: when the focused control was one of the row's controls on the previous event (a command is drawn right after a Layout, which
    /// gives every control the same id), or when the row took the same command's ValidateCommand (after a row's content changed, its ids need
    /// not lie between its bounds). A text field being edited keeps its own Copy, Paste and Delete; Duplicate and SoftDelete, which no text field
    /// takes, are eaten there too. After the row, a command aimed at it that no control took is eaten as well, so it does not reach the window's
    /// own handling. Rows of lists and tables use it, whatever their elements draw (inline editors, managed references, nested lists).
    /// </summary>
    internal static class RowCommands
    {
        private static int claimedControl;
        private static string claimedCommand;

        /// <summary>
        /// Before the row's first control: eats a row command aimed at the row. <paramref name="first"/> and <paramref name="last"/> are the
        /// row's bounding control ids on the previous event (0 before the row was first drawn).
        /// </summary>
        public static void Before(int first, int last)
        {
            Event current = Event.current;
            if (!IsBlocked(current))
            {
                return;
            }

            int focus = GUIUtility.keyboardControl;
            bool claimed = current.type == EventType.ExecuteCommand && focus != 0 && focus == claimedControl &&
                string.Equals(current.commandName, claimedCommand, StringComparison.Ordinal);
            if (claimed || Inside(focus, first, last))
            {
                if (current.type == EventType.ExecuteCommand)
                {
                    claimedControl = 0;
                    claimedCommand = null;
                }

                current.Use();
            }
        }

        /// <summary>
        /// After the row's last control: notes the focused control when a control of the row took a row command's ValidateCommand (Unity's own
        /// property handling, which acts on the ExecuteCommand that follows), and eats a row command aimed at the row that no control took.
        /// <paramref name="before"/> is the event's type when the row's controls started.
        /// </summary>
        public static void After(EventType before, int first, int last)
        {
            if (before != EventType.ValidateCommand && before != EventType.ExecuteCommand)
            {
                return;
            }

            Event current = Event.current;
            string command = current.commandName;
            if (!IsRowCommand(command) || KeptByTextField(command))
            {
                return;
            }

            int focus = GUIUtility.keyboardControl;
            if (current.type == EventType.Used)
            {
                if (before == EventType.ValidateCommand && focus != 0)
                {
                    claimedControl = focus;
                    claimedCommand = command;
                }

                return;
            }

            if (Inside(focus, first, last))
            {
                current.Use();
            }
        }

        private static bool IsBlocked(Event current)
        {
            return (current.type == EventType.ValidateCommand || current.type == EventType.ExecuteCommand) && IsRowCommand(current.commandName) &&
                !KeptByTextField(current.commandName);
        }

        private static bool Inside(int focus, int first, int last)
        {
            return focus != 0 && first != 0 && focus > first && focus < last;
        }

        private static bool IsRowCommand(string command)
        {
            switch (command)
            {
                case "Duplicate":
                case "Delete":
                case "SoftDelete":
                case "Copy":
                case "Paste":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>A text field being edited takes Copy, Paste and Delete itself (its own clipboard and selection), not Duplicate or SoftDelete.</summary>
        private static bool KeptByTextField(string command)
        {
            return EditorGUIUtility.editingTextField && (command == "Copy" || command == "Paste" || command == "Delete");
        }
    }
}