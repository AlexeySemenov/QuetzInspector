using UnityEngine;

namespace PD.QuetzInspector.Editor.Values.Lists
{
    /// <summary>
    /// The hidden object Quetz's element clipboard keeps a copied class value in (ListClipboard, Decisions.md, K35): one [SerializeReference]
    /// slot, so a managed reference graph is cloned into it when an element is copied and out of it, with new instances, when it is pasted. A
    /// struct or generic class cannot go into such a slot: its managed references are kept beside it, one slot each, in the element's order.
    /// </summary>
    internal sealed class ListClipboardHolder : ScriptableObject
    {
        [SerializeReference] internal object value;

        // Not "references": that is the key Unity writes an object's managed references under, and it refuses a field of the same name.
        [SerializeReference] internal object[] held = new object[0];
    }
}