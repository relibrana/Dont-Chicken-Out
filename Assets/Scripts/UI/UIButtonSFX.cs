using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Attach to any UI control (button, slider) to give it the menu sounds, the
/// same ones in every screen (Audio, dic 2026):
///   - moving onto it, or changing a slider's value: one sound for up / right,
///     another for down / left (AudioManager.MakeButtonMoveSound);
///   - pressing it: the select sound. A disabled control stays silent.
/// Only what a person does sounds. A screen that puts the focus somewhere when
/// it opens, or code that sets a value, does not.
/// </summary>
[DisallowMultipleComponent]
public sealed class UIButtonSFX : MonoBehaviour,
    IPointerEnterHandler,
    ISelectHandler,
    IPointerClickHandler,
    ISubmitHandler
{
    private Selectable _control;
    private Slider     _slider;
    private int        _notch;

    private bool HasFocus =>
        EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject;

    private void Awake()
    {
        _control = GetComponent<Selectable>();
        _slider  = _control as Slider;
        if (_slider != null) _slider.onValueChanged.AddListener(OnValueChanged);
    }

    // The panels also set the value without telling: the next change is
    // measured from what the bar shows, not from the last one heard.
    private void LateUpdate()
    {
        if (_slider != null) _notch = NotchOf(_slider);
    }

    // ── Moving ────────────────────────────────────────────────────────────────

    /// <summary>Pad / keyboard: only a navigation step brings a direction; focus set by code does not.</summary>
    public void OnSelect(BaseEventData eventData)
    {
        if (eventData is AxisEventData axis) MoveSound(DirectionOf(axis.moveDir));
    }

    /// <summary>Mouse: the way it was going. A control that appears under a still mouse is silent.</summary>
    public void OnPointerEnter(PointerEventData eventData)
    {
        if (!HasFocus) MoveSound(eventData.delta);
    }

    private void OnValueChanged(float _)
    {
        int notch = NotchOf(_slider);
        if (notch == _notch) return;

        if (HasFocus) MoveSound(notch > _notch ? Vector2.right : Vector2.left);
        _notch = notch;
    }

    /// <summary>
    /// A list of options sounds at each one; a continuous bar (volume) every
    /// 10 %, the pad's own step, so that dragging it does not buzz.
    /// </summary>
    private static int NotchOf(Slider slider) =>
        slider.wholeNumbers ? Mathf.RoundToInt(slider.value) : Mathf.FloorToInt(slider.normalizedValue * 10f + 0.5f);

    private static Vector2 DirectionOf(MoveDirection direction) => direction switch
    {
        MoveDirection.Up    => Vector2.up,
        MoveDirection.Right => Vector2.right,
        MoveDirection.Down  => Vector2.down,
        MoveDirection.Left  => Vector2.left,
        _                   => Vector2.zero,
    };

    private static void MoveSound(Vector2 direction)
    {
        if (AudioManager.Instance != null) AudioManager.Instance.MakeButtonMoveSound(direction);
    }

    // ── Pressing ──────────────────────────────────────────────────────────────

    public void OnPointerClick(PointerEventData eventData) => PressSound();

    /// <summary>Confirm / A on a pad or Enter on a keyboard: the same as a click.</summary>
    public void OnSubmit(BaseEventData eventData) => PressSound();

    private void PressSound()
    {
        // A slider is moved, not pressed.
        if (_slider != null || (_control != null && !_control.IsInteractable())) return;
        if (AudioManager.Instance != null) AudioManager.Instance.MakeButtonSelectedSound();
    }
}
