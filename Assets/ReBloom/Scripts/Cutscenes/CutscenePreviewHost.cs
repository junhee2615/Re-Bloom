#if UNITY_EDITOR
using System.Collections;
using UnityEngine;

namespace ReBloom.Cutscenes
{
    public sealed class CutscenePreviewHost : MonoBehaviour
    {
        public bool Busy { get; private set; }
        public string Failure { get; private set; }
        public void Run(IEnumerator routine) { Busy = true; StartCoroutine(Drive(routine)); }
        IEnumerator Drive(IEnumerator routine)
        {
            // Keep coroutine failures visible to the editor runner, instead of silently completing a queue.
            var stack = new System.Collections.Generic.Stack<IEnumerator>(); stack.Push(routine);
            while (stack.Count > 0)
            {
                object yielded = null; bool more = false;
                try { more = stack.Peek().MoveNext(); if (more) yielded = stack.Peek().Current; }
                catch (System.Exception ex) { Failure = ex.ToString(); Busy = false; yield break; }
                if (!more) { (stack.Pop() as System.IDisposable)?.Dispose(); continue; }
                if (yielded is IEnumerator nested) stack.Push(nested);
                else yield return yielded;
            }
            Busy = false;
        }
    }
}
#endif
