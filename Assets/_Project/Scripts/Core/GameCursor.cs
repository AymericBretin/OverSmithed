using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OverSmithed.Core
{
    /// <summary>
    /// The mouse cursor is only shown in menus: the main menu and the lobby scenes, the pause menu
    /// (<see cref="GamePause"/>) and other screens that say so (<see cref="SetMenuOpen"/>, for example the results
    /// screen). Everywhere else (levels, world map, story, loading) it is hidden: players use gamepads or the keyboard.
    /// It is never locked. Created by itself before the first scene, kept for the whole game, local to this machine.
    /// </summary>
    public class GameCursor : MonoBehaviour
    {
        private static GameCursor _instance;
        private static readonly HashSet<Object> OpenMenus = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _instance = null;
            OpenMenus.Clear();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            if (_instance == null)
            {
                new GameObject(nameof(GameCursor)).AddComponent<GameCursor>();
            }
        }

        /// <summary>
        /// A menu outside the menu scenes and the pause menu opens or closes (the results screen): the cursor shows
        /// while at least one is open. Call it again with false when it closes or is destroyed.
        /// </summary>
        public static void SetMenuOpen(Object menu, bool open)
        {
            if (menu == null)
            {
                return;
            }
            if (open)
            {
                OpenMenus.Add(menu);
            }
            else
            {
                OpenMenus.Remove(menu);
            }
        }

        /// <summary>True if the cursor should be visible now.</summary>
        public static bool ShouldShow
        {
            get
            {
                if (GamePause.IsOpen)
                {
                    return true;
                }
                // A destroyed menu that forgot to say it closed does not count.
                OpenMenus.RemoveWhere(menu => menu == null);
                if (OpenMenus.Count > 0)
                {
                    return true;
                }
                var scene = SceneManager.GetActiveScene().name;
                return scene == SceneNames.Menu || scene == SceneNames.Lobby || scene == SceneNames.Bootstrap;
            }
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            DontDestroyOnLoad(gameObject);
        }

        // Set every frame, not only on a change: Unity shows the cursor again by itself in some cases (Escape in the
        // Editor, switching applications) while Cursor.visible may still read false.
        private void Update()
        {
            Cursor.visible = ShouldShow;
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus)
            {
                Cursor.visible = ShouldShow;
            }
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
                // Leaving Play Mode or quitting: give the cursor back.
                Cursor.visible = true;
            }
        }
    }
}
