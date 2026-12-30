using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Scenes
{
    public class SceneLoader : MonoBehaviour
    {
        private const int LoadingUploadTimeSliceMs = 16;

        [SerializeField] private string sceneToLoad;
        [SerializeField] private bool isNetwork;

        private bool isLoadingLocalScene;

        public void LoadScene()
        {
            if (isNetwork) LoadOnlineScene();
            else LoadLocalScene();
        }

        private void LoadOnlineScene()
        {
            if (NetworkManager.Singleton.IsServer)
            {
                NetworkManager.Singleton.SceneManager.LoadScene(sceneToLoad, LoadSceneMode.Single);
            }
            else
            {
                Debug.Log("Waiting for server to load scene...");
            }
        }

        private void LoadLocalScene()
        {
            if (isLoadingLocalScene || string.IsNullOrEmpty(sceneToLoad))
                return;

            StartCoroutine(LoadLocalSceneAsyncRoutine());
        }

        private IEnumerator LoadLocalSceneAsyncRoutine()
        {
            isLoadingLocalScene = true;
            int previousUploadSlice = QualitySettings.asyncUploadTimeSlice;
            QualitySettings.asyncUploadTimeSlice = Mathf.Max(previousUploadSlice, LoadingUploadTimeSliceMs);

            try
            {
                AsyncOperation asyncLoad = SceneManager.LoadSceneAsync(sceneToLoad, LoadSceneMode.Single);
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
                isLoadingLocalScene = false;
            }
        }
    }
}
