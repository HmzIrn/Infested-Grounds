using UnityEngine;

namespace InfestedGrounds
{
    public sealed class ControllerModeSelector : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("When enabled, Scene_A uses the XR controller. When disabled, it uses the PC FPS controller.")]
        private bool useXRController;

        [SerializeField] private GameObject pcFpsController;
        [SerializeField] private GameObject xrController;

        private void Awake()
        {
            ApplySelection();
        }

        private void OnValidate()
        {
            if (!Application.isPlaying)
                ApplySelection();
        }

        private void ApplySelection()
        {
            if (pcFpsController != null)
                pcFpsController.SetActive(!useXRController);

            if (xrController != null)
                xrController.SetActive(useXRController);
        }
    }
}
