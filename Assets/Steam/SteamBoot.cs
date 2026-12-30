using System.Collections;
using Game.Rendering;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Steam
{
    public class BootstrapManager : MonoBehaviour
    {
        private const float MinimumBootSeconds = 1f;
        private const int LoadingUploadTimeSliceMs = 16;

        [Header("Next scene")]
        public string sceneToLoad = "Menu";

        private void Awake()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void Start()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            StartCoroutine(LoadSceneAsync());
        }

        private IEnumerator LoadSceneAsync()
        {
            int previousUploadSlice = QualitySettings.asyncUploadTimeSlice;
            QualitySettings.asyncUploadTimeSlice = Mathf.Max(previousUploadSlice, LoadingUploadTimeSliceMs);

            try
            {
                float startTime = Time.unscaledTime;

                yield return GameplayShaderWarmup.WarmUpProgressivelyRoutine();

                float remaining = MinimumBootSeconds - (Time.unscaledTime - startTime);
                if (remaining > 0f)
                {
                    yield return new WaitForSecondsRealtime(remaining);
                }

                string destination = Game.Tutorial.TutorialSession.Requested ? "Tutorial" : sceneToLoad;
                AsyncOperation asyncLoad = SceneManager.LoadSceneAsync(destination);
                if (asyncLoad == null)
                    yield break;

                while (!asyncLoad.isDone)
                {
                    yield return null;
                }
            }
            finally
            {
                QualitySettings.asyncUploadTimeSlice = previousUploadSlice;
            }
        }
    }
}
