namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>The order block a member sorts in (Decisions.md Q01): a non-serialized [ShowInInspector] field is a field.</summary>
    internal enum MemberCategory
    {
        Field = 0,
        Property = 1,
        Method = 2
    }

    /// <summary>How a node is built and drawn.</summary>
    internal enum PropertyKind
    {
        /// <summary>One Quetz control over a SerializedProperty: numbers, bool, string, enum, object, Color, LayerMask, curve, gradient, Quaternion.</summary>
        Leaf,

        /// <summary>Vector2/3/4, Vector2Int/3Int: one row; its components are child nodes (Decisions.md, L6).</summary>
        Vector,

        /// <summary>Rect: a foldout with the virtual Position and Size children (Decisions.md, L7).</summary>
        RectFoldout,

        /// <summary>Rect's Position or Size: a vector row over two of the Rect's fields.</summary>
        RectPart,

        /// <summary>
        /// A generic class or struct drawn by Quetz: a foldout, or inline with [InlineProperty]. BoundsInt, Bounds, RectInt and Hash128 too,
        /// over their serialized children (Decisions.md, L30).
        /// </summary>
        Composite,

        /// <summary>A Unity PropertyDrawer with IMGUI draws it; no Quetz children.</summary>
        UnityDrawn,

        /// <summary>No Unity drawer and no Quetz control (char, a fixed buffer, ...): Unity's own field.</summary>
        UnityDefault,

        /// <summary>An array or List&lt;T&gt;: its elements are child nodes once it is open; a table is a list whose settings say IsTable.</summary>
        List,

        /// <summary>A [SerializeReference] field or element: its children are the members of the runtime type of target 0's value.</summary>
        ManagedReference,

        /// <summary>A Unity object reference with [InlineEditor] on the member or its type: draws its own nested tree, never children.</summary>
        InlineEditor,

        /// <summary>A [ShowInInspector] field or property Unity does not serialize.</summary>
        Reflected,

        /// <summary>A button.</summary>
        Method,

        /// <summary>A PropertyGroupAttribute node.</summary>
        Group
    }
}