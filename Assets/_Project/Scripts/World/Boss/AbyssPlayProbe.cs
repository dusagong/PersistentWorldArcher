#if UNITY_EDITOR
using System.Collections;
using UnityEngine;

namespace PersistentWorld.World
{
    // The Editor owns the checks; this disposable component only drives genuine Play coroutines.
    public sealed class AbyssPlayProbe : MonoBehaviour
    {
        public void Run(IEnumerator checks) => StartCoroutine(checks);
    }
}
#endif
