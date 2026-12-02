using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BraillePlay.GameMenu
{
    public enum GameMenuState
    {
        MainMenu,
        LessonPopup,
        LogoutConfirm,
        Loading
    }

    public enum MenuRowSelection
    {
        Guides,
        Lessons,
        CustomLessons
    }

    /// <summary>
    /// Coordinates menu state, UI animations, spoken announcements,
    /// scene transitions, and logout confirmation.
    /// </summary>
    public class GameMenuManager : MonoBehaviour
    {
        private const string LastLessonNumberPrefKey = "BraillePlay_LastLessonNumber";
        private const string LastSceneNamePrefKey = "BraillePlay_LastSceneName";

        [Header("Data")]
        [SerializeField] private GuideDatabase guideDatabase;
        [SerializeField] private LessonDatabase lessonDatabase;

        [Header("Collaborators")]
        [SerializeField] private GameMenuNavigator navigator;
        [SerializeField] private GameMenuUI ui;
        [SerializeField] private GameMenuAccessibility accessibility;
        [SerializeField] private LessonPopupManager lessonPopup;
        [SerializeField] private GameObject logoutConfirmPanel;
        [SerializeField] private SceneLoader sceneLoader;

        [Header("Voice Audio (Logout Prompt)")]
        [SerializeField] private AudioSource voiceAudioSource;
        [SerializeField] private AudioClip logoutPromptClip;
        [SerializeField] private AudioClip logoutCancelledClip;
        [SerializeField] private bool fallbackToTtsIfNoClip = true;

        [Header("Startup & Logout")]
        [SerializeField] private bool announceWelcomeOnStart = true;
        [SerializeField] private string loginSceneName = "MainMenuNew";
        [SerializeField] private string logoutPromptMessage = "Are you sure you want to log out? Press Enter to confirm or Backspace to cancel.";
        [SerializeField] private string logoutCancelledMessage = "Logout cancelled.";

        private GameMenuState state = GameMenuState.Loading;
        private MenuRowSelection selectedRow = MenuRowSelection.Guides;

        private int guideIndex;
        private int lessonIndex;
        private bool isLoggingOut;
        private float confirmInputCooldown;

        public GameMenuState CurrentState => state;
        public MenuRowSelection SelectedRow => selectedRow;
        public int GuideIndex => guideIndex;
        public int LessonIndex => lessonIndex;

        private GuideData CurrentGuide => guideDatabase != null ? guideDatabase.Get(guideIndex) : null;
        private LessonData CurrentLesson => lessonDatabase != null ? lessonDatabase.Get(lessonIndex) : null;

        private void Awake()
        {
            if (navigator == null) navigator = GetComponent<GameMenuNavigator>();
            if (accessibility == null) accessibility = GetComponent<GameMenuAccessibility>();
            if (voiceAudioSource == null) voiceAudioSource = GetComponent<AudioSource>();
        }

        private void OnEnable()
        {
            isLoggingOut = false;

            if (navigator != null)
            {
                navigator.OnUp += HandleUp;
                navigator.OnDown += HandleDown;
                navigator.OnLeft += HandleLeft;
                navigator.OnRight += HandleRight;
                navigator.OnEnter += HandleEnter;
                navigator.OnBack += HandleBack;
                navigator.OnLongPressBackRequested += OpenLogoutConfirm;
            }

            if (ui != null)
            {
                ui.OnCustomLessonsClicked += HandleCustomLessonsClicked;
            }
        }

        private void OnDisable()
        {
            if (navigator != null)
            {
                navigator.OnUp -= HandleUp;
                navigator.OnDown -= HandleDown;
                navigator.OnLeft -= HandleLeft;
                navigator.OnRight -= HandleRight;
                navigator.OnEnter -= HandleEnter;
                navigator.OnBack -= HandleBack;
                navigator.OnLongPressBackRequested -= OpenLogoutConfirm;
            }

            if (ui != null)
            {
                ui.OnCustomLessonsClicked -= HandleCustomLessonsClicked;
            }
        }

        private void Start()
        {
            SetLogoutPanelActive(false);
            state = GameMenuState.Loading;
            SetInputLocked(true);

            if (ProgressManager.Instance != null && !ProgressManager.Instance.IsLoaded)
            {
                ProgressManager.Instance.OnProgressLoaded += BeginMenu;
            }
            else
            {
                BeginMenu();
            }
        }

        private void Update()
        {
            if (confirmInputCooldown > 0f)
            {
                confirmInputCooldown -= Time.unscaledDeltaTime;
            }
        }

        private bool ConsumeReturnTarget(out string returnSceneName, out int returnLessonNumber)
        {
            returnSceneName = string.Empty;
            returnLessonNumber = -1;

            if (PlayerPrefs.HasKey(LastSceneNamePrefKey))
            {
                returnSceneName = PlayerPrefs.GetString(LastSceneNamePrefKey, string.Empty);
                PlayerPrefs.DeleteKey(LastSceneNamePrefKey);
            }

            if (MenuReturn.Consume(out int finishedLessonNumber) && finishedLessonNumber > 0)
            {
                PlayerPrefs.DeleteKey(LastLessonNumberPrefKey);
                returnLessonNumber = finishedLessonNumber;
            }
            else if (PlayerPrefs.HasKey(LastLessonNumberPrefKey))
            {
                int savedLessonNumber = PlayerPrefs.GetInt(LastLessonNumberPrefKey, -1);
                PlayerPrefs.DeleteKey(LastLessonNumberPrefKey);
                if (savedLessonNumber > 0)
                {
                    returnLessonNumber = savedLessonNumber;
                }
            }

            return !string.IsNullOrWhiteSpace(returnSceneName) || returnLessonNumber > 0;
        }

        private void BeginMenu()
        {
            if (ProgressManager.Instance != null)
            {
                ProgressManager.Instance.OnProgressLoaded -= BeginMenu;
            }

            ApplyReturnFromQuizIfAny();

            bool returningFromLesson = ConsumeReturnTarget(out string returnSceneName, out int returnLessonNumber);
            int guideCount = guideDatabase != null ? guideDatabase.Count : 0;
            int lessonCount = lessonDatabase != null ? lessonDatabase.Count : 0;

            guideIndex = 0;
            lessonIndex = returningFromLesson
                ? FindLessonIndex(returnLessonNumber, lessonCount)
                : 0;
            selectedRow = returningFromLesson ? MenuRowSelection.Lessons : MenuRowSelection.Guides;

            if (ui != null)
            {
                ui.Initialize(
                    CurrentGuide, guideIndex > 0, guideIndex < guideCount - 1,
                    CurrentLesson, lessonIndex > 0, lessonIndex < lessonCount - 1,
                    startOnGuides: !returningFromLesson);
            }

            state = GameMenuState.MainMenu;
            SetInputLocked(false);

            bool welcome = announceWelcomeOnStart && !returningFromLesson;
            if (accessibility != null)
            {
                accessibility.AnnounceRowSelected(selectedRow, CurrentGuide, CurrentLesson, includeWelcome: welcome);
            }
        }

        private int FindLessonIndex(int lessonNumber, int lessonCount)
        {
            if (lessonDatabase == null) return 0;

            for (int i = 0; i < lessonCount; i++)
            {
                LessonData lesson = lessonDatabase.Get(i);
                if (lesson != null && lesson.LessonNumber == lessonNumber)
                {
                    return i;
                }
            }

            return 0;
        }

        private void ApplyReturnFromQuizIfAny()
        {
            SceneLoader.QuizLaunchContext? pending = SceneLoader.ConsumePendingQuiz();
            if (pending == null || ProgressManager.Instance == null) return;
        }

        private void SetInputLocked(bool locked)
        {
            if (navigator != null)
            {
                navigator.InputLocked = locked;
            }
        }

        private void SetLogoutPanelActive(bool active)
        {
            if (logoutConfirmPanel != null)
            {
                logoutConfirmPanel.SetActive(active);
            }
        }

        private void PlayVoiceClipOrFallback(AudioClip clip, string fallbackMessage)
        {
            if (clip != null)
            {
                if (voiceAudioSource != null)
                {
                    voiceAudioSource.Stop();
                    voiceAudioSource.clip = clip;
                    voiceAudioSource.Play();
                }
                return;
            }

            if (fallbackToTtsIfNoClip && TTSManager.Instance != null && !string.IsNullOrEmpty(fallbackMessage))
            {
                TTSManager.Instance.Speak(fallbackMessage);
            }
        }

        private void StopVoiceClip()
        {
            if (voiceAudioSource != null)
            {
                voiceAudioSource.Stop();
                voiceAudioSource.clip = null;
            }
        }

        private void HandleUp()
        {
            if (state != GameMenuState.MainMenu) return;

            if (selectedRow == MenuRowSelection.Lessons) SwitchRow(MenuRowSelection.Guides);
            else if (selectedRow == MenuRowSelection.CustomLessons) SwitchRow(MenuRowSelection.Lessons);
        }

        private void HandleDown()
        {
            if (state != GameMenuState.MainMenu) return;

            if (selectedRow == MenuRowSelection.Guides) SwitchRow(MenuRowSelection.Lessons);
            else if (selectedRow == MenuRowSelection.Lessons) SwitchRow(MenuRowSelection.CustomLessons);
        }

        private void SwitchRow(MenuRowSelection newRow)
        {
            MenuRowSelection oldRow = selectedRow;
            SetInputLocked(true);

            Action done = () =>
            {
                selectedRow = newRow;
                SetInputLocked(false);

                if (accessibility != null)
                {
                    accessibility.AnnounceRowSelected(newRow, CurrentGuide, CurrentLesson);
                }
            };

            if (ui == null)
            {
                done();
                return;
            }

            bool involvesCustomButton = oldRow == MenuRowSelection.CustomLessons || newRow == MenuRowSelection.CustomLessons;

            if (involvesCustomButton)
                ui.PlayCustomFocus(newRow == MenuRowSelection.CustomLessons, done);
            else
                ui.PlayRowSwitch(newRow == MenuRowSelection.Lessons, done);
        }

        private void HandleLeft()
        {
            if (state == GameMenuState.MainMenu)
            {
                MoveSelection(-1);
                return;
            }

            if (state == GameMenuState.LessonPopup && lessonPopup != null)
            {
                SetInputLocked(true);
                lessonPopup.HandleLeft(() => SetInputLocked(false));
            }
        }

        private void HandleRight()
        {
            if (state == GameMenuState.MainMenu)
            {
                MoveSelection(1);
                return;
            }

            if (state == GameMenuState.LessonPopup && lessonPopup != null)
            {
                SetInputLocked(true);
                lessonPopup.HandleRight(() => SetInputLocked(false));
            }
        }

        private void MoveSelection(int direction)
        {
            if (selectedRow == MenuRowSelection.CustomLessons) return;

            if (selectedRow == MenuRowSelection.Guides)
            {
                int count = guideDatabase != null ? guideDatabase.Count : 0;
                if (count == 0) return;

                int newIndex = Mathf.Clamp(guideIndex + direction, 0, count - 1);
                if (newIndex == guideIndex) return;

                guideIndex = newIndex;
                SetInputLocked(true);

                Action onComplete = () =>
                {
                    SetInputLocked(false);
                    if (accessibility != null && CurrentGuide != null)
                    {
                        accessibility.AnnounceCarouselItem(CurrentGuide.GuideTitle, CurrentGuide.TitleClip);
                    }
                };

                if (ui != null)
                    ui.PlayGuideCarousel(CurrentGuide, direction, guideIndex > 0, guideIndex < count - 1, onComplete);
                else
                    onComplete();
            }
            else
            {
                int count = lessonDatabase != null ? lessonDatabase.Count : 0;
                if (count == 0) return;

                int newIndex = Mathf.Clamp(lessonIndex + direction, 0, count - 1);
                if (newIndex == lessonIndex) return;

                lessonIndex = newIndex;
                SetInputLocked(true);

                Action onComplete = () =>
                {
                    SetInputLocked(false);
                    if (accessibility != null && CurrentLesson != null)
                    {
                        accessibility.AnnounceCarouselItem(CurrentLesson.LessonTitle, CurrentLesson.TitleClip);
                    }
                };

                if (ui != null)
                    ui.PlayLessonCarousel(CurrentLesson, direction, lessonIndex > 0, lessonIndex < count - 1, onComplete);
                else
                    onComplete();
            }
        }

        private void HandleEnter()
        {
            if (state == GameMenuState.LogoutConfirm)
            {
                if (confirmInputCooldown <= 0f)
                {
                    ConfirmLogout();
                }
                return;
            }

            if (state == GameMenuState.MainMenu)
            {
                switch (selectedRow)
                {
                    case MenuRowSelection.Guides:
                        if (CurrentGuide != null && sceneLoader != null)
                        {
                            state = GameMenuState.Loading;
                            SetInputLocked(true);
                            sceneLoader.LoadGuide(CurrentGuide.SceneName);
                        }
                        break;

                    case MenuRowSelection.Lessons:
                        if (CurrentLesson == null || lessonPopup == null) return;
                        state = GameMenuState.LessonPopup;
                        SetInputLocked(true);
                        lessonPopup.Open(CurrentLesson, this, () => SetInputLocked(false));
                        break;

                    case MenuRowSelection.CustomLessons:
                        OpenCustomLessons();
                        break;
                }
                return;
            }

            if (state == GameMenuState.LessonPopup && lessonPopup != null)
            {
                lessonPopup.HandleEnter();
            }
        }

        private void HandleCustomLessonsClicked()
        {
            if (state != GameMenuState.MainMenu) return;
            OpenCustomLessons();
        }

        private void OpenCustomLessons()
        {
            if (sceneLoader == null) return;

            state = GameMenuState.Loading;
            SetInputLocked(true);
            sceneLoader.LoadCustomLessons();
        }

        private void HandleBack()
        {
            if (state == GameMenuState.LogoutConfirm)
            {
                if (confirmInputCooldown <= 0f)
                {
                    CancelLogout();
                }
                return;
            }

            if (state != GameMenuState.LessonPopup || lessonPopup == null) return;

            SetInputLocked(true);
            lessonPopup.Close(this, () =>
            {
                state = GameMenuState.MainMenu;
                SetInputLocked(false);
            });
        }

        public void OpenLogoutConfirm()
        {
            if (isLoggingOut || state == GameMenuState.LogoutConfirm) return;

            confirmInputCooldown = 0.25f;
            state = GameMenuState.LogoutConfirm;
            SetInputLocked(false);
            SetLogoutPanelActive(true);

            PlayVoiceClipOrFallback(logoutPromptClip, logoutPromptMessage);
        }

        public void CancelLogout()
        {
            if (state != GameMenuState.LogoutConfirm) return;

            confirmInputCooldown = 0f;
            SetLogoutPanelActive(false);
            state = GameMenuState.MainMenu;
            SetInputLocked(false);

            PlayVoiceClipOrFallback(logoutCancelledClip, logoutCancelledMessage);
        }

        public void ConfirmLogout()
        {
            if (isLoggingOut) return;
            isLoggingOut = true;

            confirmInputCooldown = 0f;
            SetLogoutPanelActive(false);
            state = GameMenuState.Loading;
            SetInputLocked(true);
            StopVoiceClip();

            if (string.IsNullOrEmpty(loginSceneName))
            {
                Debug.LogWarning("[GameMenuManager] loginSceneName is empty.", this);
                isLoggingOut = false;
                state = GameMenuState.MainMenu;
                SetInputLocked(false);
                return;
            }

            SceneManager.LoadScene(loginSceneName);
        }
    }
}