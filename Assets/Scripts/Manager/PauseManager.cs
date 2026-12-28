using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using TMPro;
using UnityEngine.UI;

public class PauseManager : MonoBehaviour
{
    public static PauseManager instance;

    [SerializeField] private GameObject pauseMenuUI;
    [SerializeField] private GameObject selectedFirstButton;
    [SerializeField] private TextMeshProUGUI playerName;
    [SerializeField] private Image playerUI;

    [Tooltip("Prefab del aviso de mando desconectado (Prefabs/UI/ControllerLostMenu). Vacío = la partida no se para.")]
    [SerializeField] private ControllerLostMenu controllerLostMenu;

    public bool isPaused { get; private set; } = false;

    private PlayerController currentPlayerController = null;
    private int _openedFrame = -1;

    // ── Unity lifecycle ───────────────────────────────────────────────────────

    private void Awake()
    {
        if (instance == null)
            instance = this;
        else
            Destroy(gameObject);
    }

    private void Start()
    {
        if (controllerLostMenu != null) Instantiate(controllerLostMenu);
    }

    // ── Public API ────────────────────────────────────────────────────────────

    public void TogglePauseMenu()
    {
        if (isPaused) Resume();
        else Pause();
    }

    public void Resume()
    {
        if (!pauseMenuUI.activeSelf) return;
        // Start is also "Back" in the menu: without this, the very press that
        // opened it could close it (it did, on the first pause of P2, P3 and P4).
        if (Time.frameCount == _openedFrame) return;

        AudioManager.Instance.MakeButtonSelectedSound();
        ClosePauseMenu();
        Unfreeze();

        EventSystem.current.SetSelectedGameObject(null);
    }

    public void Pause(PlayerController currentPC = null)
    {
        if (isPaused) return;

        AudioManager.Instance.MakeButtonSelectedSound();
        Freeze();
        pauseMenuUI.SetActive(true);
        _openedFrame = Time.frameCount;

        if (currentPC != null)
        {
            currentPlayerController = currentPC;
            currentPlayerController.playerInput.SwitchCurrentActionMap("UI");
            playerName.text = $"Player {currentPlayerController.playerIndex + 1}";
            playerUI.material = currentPlayerController.playerMat;

            var uiModule = EventSystem.current.GetComponent<InputSystemUIInputModule>();
            if (uiModule != null)
                uiModule.actionsAsset = currentPC.playerInput.actions;
        }

        EventSystem.current.SetSelectedGameObject(selectedFirstButton);
    }

    /// <summary>
    /// Stops the match for ControllerLostMenu, which decides when it goes on
    /// (dic 2026). Takes the place of the pause menu if it was open.
    /// </summary>
    public void Hold()
    {
        ClosePauseMenu();
        Freeze();
    }

    public void ReleaseHold() => Unfreeze();

    private void ClosePauseMenu()
    {
        pauseMenuUI.SetActive(false);
        if (currentPlayerController == null) return;

        currentPlayerController.playerInput.SwitchCurrentActionMap("Player");
        currentPlayerController = null;
    }

    private void Freeze()
    {
        isPaused = true;
        Time.timeScale = 0f;

        // A rumble ends on game time, which has just stopped.
        foreach (PlayerController player in GameManager.instance.InGamePlayers)
            if (player != null) player.StopRumble();
    }

    private void Unfreeze()
    {
        isPaused = false;
        Time.timeScale = 1f;
    }

    public void GoToMenu()
    {
        AudioManager.Instance.MakeButtonSelectedSound();
        AudioManager.Instance.PlayMusicWithIntro("BGM_Menu_A1", "BGM_Menu_B");
        Time.timeScale = 1f;
        SceneTransitionService.Instance.LoadMenu();
    }

    public void RestartGame()
    {
        AudioManager.Instance.MakeButtonSelectedSound();
        Time.timeScale = 1f;
        SceneTransitionService.Instance.LoadSpecificScene("Main_Level");
    }
}