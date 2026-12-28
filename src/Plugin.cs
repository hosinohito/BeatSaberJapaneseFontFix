using System;
using System.Collections;
using IPA;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BeatSaberJapaneseFontFix
{
    [Plugin(RuntimeOptions.SingleStartInit)]
    public sealed class Plugin
    {
        private readonly IPA.Logging.Logger log;
        private FontFixCore? core;
        private GameObject? runner;
        [Init] public Plugin(IPA.Logging.Logger logger) { log = logger; }

        [OnStart] public void Start()
        {
            if (core != null) return;
            try
            {
                core = new FontFixCore(s => log.Info(s));
                core.Install();
                runner = new GameObject("BeatSaberJapaneseFontFix");
                UnityEngine.Object.DontDestroyOnLoad(runner);
                runner.AddComponent<FontFixDriver>().Initialize(core);
            }
            catch (Exception e)
            {
                log.Error("Japanese font initialization failed: " + e.GetType().Name);
                Exit();
            }
        }

        [OnExit] public void Exit()
        {
            if (runner != null) UnityEngine.Object.Destroy(runner);
            runner = null;
            core?.Dispose(); core = null;
        }
    }

    public sealed class FontFixDriver : MonoBehaviour
    {
        private FontFixCore? core;
        private Coroutine? pending;
        internal void Initialize(FontFixCore fix)
        {
            core = fix;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Schedule();
        }
        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name.IndexOf("Menu", StringComparison.OrdinalIgnoreCase) >= 0) Schedule();
        }
        private void Schedule()
        {
            if (pending != null) StopCoroutine(pending);
            pending = StartCoroutine(RefreshWhenReady());
        }
        private IEnumerator RefreshWhenReady()
        {
            yield return null;
            core?.Refresh();
            yield return new WaitForSecondsRealtime(0.5f);
            core?.Refresh();
            yield return new WaitForSecondsRealtime(2f);
            core?.Refresh();
            pending = null;
        }
        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            StopAllCoroutines();
            core = null;
        }
    }
}
