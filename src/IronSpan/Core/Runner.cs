using UnityEngine;

namespace IronSpan.Core
{
    /// <summary>A persistent GameObject that lets plain classes run coroutines.</summary>
    internal class Runner : MonoBehaviour
    {
        private static Runner _instance;

        public static bool Exists => _instance != null;

        public static Runner Instance
        {
            get
            {
                if (_instance == null)
                {
                    var go = new GameObject("[IronSpan]");
                    DontDestroyOnLoad(go);
                    _instance = go.AddComponent<Runner>();
                }
                return _instance;
            }
        }

        private bool _watching;

        /// <summary>Start polling for the key that closes open messages.</summary>
        public void Watch() => _watching = true;

        private void Update()
        {
            if (_watching) _watching = Notify.Poll();
        }

        public static void DestroyInstance()
        {
            if (_instance != null) Destroy(_instance.gameObject);
            _instance = null;
        }
    }
}
