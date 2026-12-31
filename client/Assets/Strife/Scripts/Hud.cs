using Mapbox.BaseModule.Map;
using Mapbox.Example.Scripts.Map;
using Mapbox.LocationModule;
using Strife.World;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Strife
{
    /// Status line, and a switch between the player's real location and a
    /// fixed spot in the test area. Runs before the map starts.
    [DefaultExecutionOrder(-100)]
    public class Hud : MonoBehaviour
    {
        const string VisitKey = "visit";

        public MapboxMapBehaviour Map;
        public LocationProviderFactory Location;
        public string AreaName;
        public Text Status, ButtonLabel, LookLabel;
        public Button Switch, SwitchLook;
        public RectTransform Safe;

        bool visiting;
        float smoothed = 1 / 60f;

        void Awake()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            visiting = PlayerPrefs.GetInt(VisitKey, 1) == 1;
            Location.LocationProviderType = visiting ? LocationProviderType.StaticLocationProvider : LocationProviderType.UnityLocationProvider;
            ButtonLabel.text = visiting ? "Go to my location" : "Go to " + AreaName;
            SwitchLook.gameObject.SetActive(Style.Picker);
            LookLabel.text = Style.Name;
            SwitchLook.onClick.AddListener(() =>
            {
                Style.Switch();
                SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
            });
            Switch.onClick.AddListener(() =>
            {
                PlayerPrefs.SetInt(VisitKey, visiting ? 0 : 1);
                SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
            });
        }

        void Update()
        {
            var area = Screen.safeArea;
            Safe.anchorMin = new Vector2(area.xMin / Screen.width, area.yMin / Screen.height);
            Safe.anchorMax = new Vector2(area.xMax / Screen.width, area.yMax / Screen.height);

            smoothed = Mathf.Lerp(smoothed, Time.unscaledDeltaTime, .05f);
            var fps = Mathf.RoundToInt(1 / smoothed) + " fps";
            if (Map.InitializationStatus < InitializationStatus.ReadyForUpdates) Status.text = "Loading map";
            else if (visiting) Status.text = $"Visiting {AreaName}  ·  {fps}";
            else if (Location.DefaultLocationProvider == null) Status.text = "Location is off. Turn it on for Strife in Settings.";
            else Status.text = $"GPS within {Location.DefaultLocationProvider.CurrentLocation.Accuracy:0} m  ·  {fps}";
        }
    }
}
