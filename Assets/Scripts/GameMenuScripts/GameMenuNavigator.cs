using System;
using UnityEngine;

namespace BraillePlay.GameMenu
{
    /// <summary>
    /// Reads BrailleMapping events, optional keyboard inputs, and LongPressBackDetector
    /// events, then raises high-level menu events while respecting InputLocked.
    /// </summary>
    public class GameMenuNavigator : MonoBehaviour
    {
        public event Action OnUp;
        public event Action OnDown;
        public event Action OnLeft;
        public event Action OnRight;
        public event Action OnEnter;
        public event Action OnBack;
        public event Action OnLongPressBackRequested;

        [SerializeField] private bool enableKeyboardFallback = true;

        public bool InputLocked { get; set; }

        private LongPressBackDetector _subscribedDetector;

        private void OnEnable()
        {
            BrailleMapping.OnUp += HandleUp;
            BrailleMapping.OnDown += HandleDown;
            BrailleMapping.OnLeft += HandleLeft;
            BrailleMapping.OnRight += HandleRight;
            BrailleMapping.OnSubmit += HandleEnter;
            BrailleMapping.OnDeleteOrNo += HandleBack;

            TrySubscribeToDetector();
        }

        private void OnDisable()
        {
            BrailleMapping.OnUp -= HandleUp;
            BrailleMapping.OnDown -= HandleDown;
            BrailleMapping.OnLeft -= HandleLeft;
            BrailleMapping.OnRight -= HandleRight;
            BrailleMapping.OnSubmit -= HandleEnter;
            BrailleMapping.OnDeleteOrNo -= HandleBack;

            UnsubscribeFromDetector();
        }

        private void OnDestroy()
        {
            UnsubscribeFromDetector();
        }

        private void Update()
        {
            if (_subscribedDetector != LongPressBackDetector.Instance)
            {
                UnsubscribeFromDetector();
                TrySubscribeToDetector();
            }

            if (!enableKeyboardFallback || InputLocked) return;

            if (Input.GetKeyDown(KeyCode.UpArrow)) HandleUp();
            else if (Input.GetKeyDown(KeyCode.DownArrow)) HandleDown();
            else if (Input.GetKeyDown(KeyCode.LeftArrow)) HandleLeft();
            else if (Input.GetKeyDown(KeyCode.RightArrow)) HandleRight();
            else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) HandleEnter();
            else if (Input.GetKeyDown(KeyCode.Escape)) HandleBack();
        }

        private void TrySubscribeToDetector()
        {
            LongPressBackDetector detector = LongPressBackDetector.Instance;
            if (detector == null || _subscribedDetector == detector) return;

            detector.OnLongPressBack += HandleLongPressBack;
            _subscribedDetector = detector;
        }

        private void UnsubscribeFromDetector()
        {
            if (_subscribedDetector == null) return;

            _subscribedDetector.OnLongPressBack -= HandleLongPressBack;
            _subscribedDetector = null;
        }

        private void HandleLongPressBack()
        {
            if (!isActiveAndEnabled || InputLocked) return;
            OnLongPressBackRequested?.Invoke();
        }

        private void HandleUp() { if (!InputLocked) OnUp?.Invoke(); }
        private void HandleDown() { if (!InputLocked) OnDown?.Invoke(); }
        private void HandleLeft() { if (!InputLocked) OnLeft?.Invoke(); }
        private void HandleRight() { if (!InputLocked) OnRight?.Invoke(); }
        private void HandleEnter() { if (!InputLocked) OnEnter?.Invoke(); }
        private void HandleBack() { if (!InputLocked) OnBack?.Invoke(); }
    }
}