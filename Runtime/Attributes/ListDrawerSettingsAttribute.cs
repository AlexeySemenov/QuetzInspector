using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Configures how a list or array is drawn.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    [DontApplyToListElements]
    public sealed class ListDrawerSettingsAttribute : Attribute
    {
        public bool HideAddButton;
        public bool HideRemoveButton;
        public string ListElementLabelName;
        public string CustomAddFunction;
        public string CustomRemoveElementFunction;
        public string OnTitleBarGUI;
        public string OnBeginListElementGUI;
        public string OnEndListElementGUI;
        public string ElementColor;
        public bool AddCopiesLastElement;
        public bool ShowFoldout = true;

        private bool showPaging;
        private bool draggableItems;
        private int numberOfItemsPerPage;
        private bool defaultExpandedState;
        private bool showIndexLabels;

        public bool PagingHasValue { get; private set; }

        public bool DraggableHasValue { get; private set; }

        public bool NumberOfItemsPerPageHasValue { get; private set; }

        public bool DefaultExpandedStateHasValue { get; private set; }

        public bool ShowIndexLabelsHasValue { get; private set; }

        public bool ShowPaging
        {
            get => showPaging;
            set
            {
                showPaging = value;
                PagingHasValue = true;
            }
        }

        public bool DraggableItems
        {
            get => draggableItems;
            set
            {
                draggableItems = value;
                DraggableHasValue = true;
            }
        }

        public int NumberOfItemsPerPage
        {
            get => numberOfItemsPerPage;
            set
            {
                numberOfItemsPerPage = value;
                NumberOfItemsPerPageHasValue = true;
            }
        }

        public bool DefaultExpandedState
        {
            get => defaultExpandedState;
            set
            {
                defaultExpandedState = value;
                DefaultExpandedStateHasValue = true;
            }
        }

        public bool ShowIndexLabels
        {
            get => showIndexLabels;
            set
            {
                showIndexLabels = value;
                ShowIndexLabelsHasValue = true;
            }
        }
    }
}