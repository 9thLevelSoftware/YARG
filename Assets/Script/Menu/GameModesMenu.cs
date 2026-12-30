using System.Linq;
using TMPro;
using UnityEngine;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Localization;
using YARG.Menu.Career;
using YARG.Menu.DrumLessons;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;

namespace YARG.Menu
{
    public class GameModesMenu : MonoBehaviour
    {
        [SerializeField]
        private TextMeshProUGUI _versionText;

        private DrumLessonScreen _drumLessons;

        private void Start()
        {
            _versionText.text = GlobalVariables.Instance.CurrentVersion;
            AddDrumLessonsButton();
        }

        /// <summary>
        /// Adds a button like the others in code, so that the prefab stays the same as upstream's.
        /// </summary>
        private void AddDrumLessonsButton()
        {
            var group = GetComponentInChildren<NavigationGroup>(true);
            var practice = group.Navigatables.OfType<NavigatableButton>().FirstOrDefault(i => i.name == "Practice");
            if (practice == null)
            {
                YargLogger.LogWarning("Couldn't find the button to put the drum lessons below!");
                return;
            }

            var button = Instantiate(practice, practice.transform.parent);
            button.name = "Drum Lessons";
            button.transform.SetSiblingIndex(practice.transform.GetSiblingIndex() + 1);
            button.GetComponentInChildren<LocalizeText>(true).GetComponent<TextMeshProUGUI>().text =
                Localize.Key("Menu.DrumLessons.Title");
            button.ReplaceOnClickEvent(DrumLessons);
            group.InsertNavigatable(group.Navigatables.ToList().IndexOf(practice) + 1, button);
        }

        public void DrumLessons()
        {
            if (_drumLessons == null)
            {
                _drumLessons = DrumLessonScreen.Create(transform, _versionText.font);
            }

            _drumLessons.Open();
        }

        private void OnEnable()
        {
            // Set navigation scheme
            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                NavigationScheme.Entry.NavigateSelect,
                NavigationScheme.Entry.NavigateUp,
                NavigationScheme.Entry.NavigateDown,
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", () => MenuManager.Instance.PopMenu())
            }, true));
        }

        public void CareerList()
        {
            var menu = MenuManager.Instance.PushMenu(MenuManager.Menu.CareerList, false);
            menu.gameObject.SetActive(true);
        }

        public void Practice()
        {
            var menu = MenuManager.Instance.PushMenu(MenuManager.Menu.MusicLibrary, false);

            MusicLibraryMenu.LibraryMode = MusicLibraryMode.Practice;

            menu.gameObject.SetActive(true);
        }

        public void Replays()
        {
            MenuManager.Instance.PushMenu(MenuManager.Menu.History);
        }

        public void Back()
        {
            MenuManager.Instance.PopMenu();
        }

        private void OnDisable()
        {
            // Closes on top of this menu, so its buttons have to go first
            if (_drumLessons != null)
            {
                _drumLessons.Close();
            }

            Navigator.Instance?.PopScheme();
        }
    }
}