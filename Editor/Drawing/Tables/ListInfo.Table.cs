using PD.QuetzInspector.Editor.Drawing.Tables;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>
    /// The table drawer's part of a table node (Decisions.md, L26): the rows the last Layout reserved, so every other event of the frame draws
    /// the same rows, and the table's columns, which are kept per tree and list path (TableColumns) and only referenced here.
    /// </summary>
    internal sealed partial class ListInfo
    {
        /// <summary>The rows drawn this frame, set on Layout: the rows every target has while the table is open, else 0.</summary>
        internal int TableRows;

        /// <summary>The columns the last Layout drew with; null until the table was first drawn open.</summary>
        internal TableColumns Columns;
    }
}