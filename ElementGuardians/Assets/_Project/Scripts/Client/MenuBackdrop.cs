using System.Linq;
using EG.Data;
using EG.Net;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EG.Client
{
    /// The main menu's backdrop (T70, SPEC-v3 §9.4): the Highland behind the pages. The Highland level's own scene is loaded
    /// additively, dressed as the level is (its light, its pollen); two mages wait on a stretch of its path and the camera
    /// glides slowly over them (CameraRig.Backdrop). It comes up on the idle menu and stays while a game the menu started gets
    /// going; it goes once that game is joined, before the level can load the same scene, and the arena's light comes back.
    public sealed class MenuBackdrop
    {
        public const string Biome = "Highland";
        /// A stretch of the Highland's path between its second and third fights; the arena (round the origin) far out of view.
        public static readonly Vector3 Spot = new(-1f, 0f, -84f);

        readonly Transform _root;
        readonly MapAsset _map;
        MageAnimator[] _anims = new MageAnimator[0];
        bool _up, _loading;

        public MenuBackdrop(Transform root, ContentRegistry registry)
        {
            _root = root;
            _map = registry.Maps.Find(m => m.Biome != null && m.Biome.name == Biome);
        }

        /// On the menu once it is idle (nothing asked from the command line); kept while a game the menu started gets going.
        public static bool Wanted(bool menu, bool idle, bool up) => menu && (up || idle);

        public static string SceneOf(ContentRegistry registry) => registry.Maps.Find(m => m.Biome != null && m.Biome.name == Biome)?.Scene;

        /// Loading or loaded: the camera looks at it (the dark till it is there, not the arena first).
        public bool Up => _up;
        /// Loaded and dressed.
        public bool Ready { get; private set; }

        public void Update(bool menu, bool idle)
        {
            bool want = Wanted(menu, idle, _up);
            if (want && !_up) Show();
            else if (!want && _up) Hide();
        }

        void Show()
        {
            if (_map == null || string.IsNullOrEmpty(_map.Scene) || SceneManager.GetSceneByName(_map.Scene).isLoaded) return;   // the level's own still going
            _up = _loading = true;
            SceneManager.LoadSceneAsync(_map.Scene, LoadSceneMode.Additive).completed += _ =>
            {
                _loading = false;
                var scene = SceneManager.GetSceneByName(_map.Scene);
                if (!_up) { SceneManager.UnloadSceneAsync(scene); return; }   // the game was joined while it loaded
                WorldView.Dress(scene, _map.Biome, _root);
                var mages = new GameObject("Mages");
                SceneManager.MoveGameObjectToScene(mages, scene);   // they go with it
                _anims = Mages(mages.transform).Select(m => new MageAnimator(m.GetComponentInChildren<Animator>(), m.GetComponent<MageRig>())).ToArray();
                Ready = true;
                EventLog.Begin("menu_backdrop", 0).Add("state", "up").Add("seconds", Time.realtimeSinceStartup).Add("scenes", WorldView.Scenes()).End();
            };
        }

        void Hide()
        {
            _up = Ready = false;
            foreach (var a in _anims) a.Dispose();
            _anims = new MageAnimator[0];
            if (!_loading) { SceneManager.UnloadSceneAsync(_map.Scene); Lighting.Apply(_root, Lighting.Arena); }
            EventLog.Begin("menu_backdrop", 0).Add("state", "down").End();
        }

        /// The two who wait: a fire mage and a water mage side by side at the spot, left of the menu's panel, facing the camera
        /// and half turned to each other.
        public static GameObject[] Mages(Transform parent) =>
            new[] { ("Fire", new Vector3(-8.1f, 0f, 0f), 160f), ("Water", new Vector3(-6.8f, 0f, -1f), 205f) }.Select(m =>   // on open grass, clear of a bush
            {
                var prefab = Resources.Load<GameObject>($"Mages/Mage_{m.Item1}");
                var go = Object.Instantiate(prefab, Spot + m.Item2, Quaternion.Euler(0f, m.Item3, 0f), parent);
                go.name = prefab.name;
                return go;
            }).ToArray();
    }
}
