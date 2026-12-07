using System;

namespace PD.QuetzInspector
{
    /// <summary>The base of the attributes that gather members into a group. A path such as "Row/Column" nests groups.</summary>
    public abstract class PropertyGroupAttribute : Attribute
    {
        public string GroupID;
        public string GroupName;
        public float Order;

        protected PropertyGroupAttribute(string groupId, float order)
        {
            GroupID = groupId;
            Order = order;
            int separator = groupId?.LastIndexOf('/') ?? -1;
            GroupName = separator >= 0 ? groupId.Substring(separator + 1) : groupId;
        }
    }
}