using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace WareFlow.Game
{
    /// <summary>
    /// Hover hints in the built game. UI Toolkit shows a VisualElement's tooltip in the editor only, so the HUD draws its
    /// own: whatever the pointer rests on for a moment that has a tooltip (a button's hint, a decision option's cost, why
    /// a dock button is off, a tab's description), or the nearest element round it that has one, gets a small dark box
    /// beside the pointer, kept on screen. It goes as soon as the pointer moves off or a button is pressed.
    /// </summary>
    public sealed partial class Hud
    {
        Label tooltipBox;
        VisualElement tooltipFor;
        float tooltipSince;
        const float TOOLTIP_DELAY = 0.45f;

        void BuildTooltip(VisualElement root)
        {
            tooltipBox = Ui.T("", 12, Ink);
            tooltipBox.pickingMode = PickingMode.Ignore;
            tooltipBox.style.position = Position.Absolute;
            tooltipBox.style.maxWidth = 340;
            tooltipBox.style.backgroundColor = new Color(0.05f, 0.06f, 0.08f, 0.96f);
            tooltipBox.style.borderTopWidth = tooltipBox.style.borderBottomWidth = tooltipBox.style.borderLeftWidth = tooltipBox.style.borderRightWidth = 1;
            tooltipBox.style.borderTopColor = tooltipBox.style.borderBottomColor = tooltipBox.style.borderLeftColor = tooltipBox.style.borderRightColor = new Color(1, 1, 1, 0.12f);
            Round(tooltipBox, 5);
            Pad(tooltipBox, 5, 8);
            tooltipBox.style.display = DisplayStyle.None;
            root.Add(tooltipBox);
        }

        /// <summary>The element under the pointer that carries a hint, or null.</summary>
        VisualElement HintedUnder(Vector2 screen)
        {
            var panel = doc != null && doc.rootVisualElement != null ? doc.rootVisualElement.panel : null;
            if (panel == null) return null;
            var at = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
            for (var e = panel.Pick(at); e != null; e = e.parent)
                if (!string.IsNullOrEmpty(e.tooltip)) return e;
            return null;
        }

        void UpdateTooltip()
        {
            if (tooltipBox == null) return;
            var mouse = Mouse.current;
            if (mouse == null || mouse.leftButton.isPressed || mouse.rightButton.isPressed)
            {
                HideTooltip();
                return;
            }
            var pos = mouse.position.ReadValue();
            var hinted = HintedUnder(pos);
            // the right panel is drawn again a few times a second: the same hint on the element that took the place of the
            // one under the pointer (now gone from the panel) is the same hint, and keeps its time
            if (hinted != null && tooltipFor != null && hinted != tooltipFor && tooltipFor.panel == null && hinted.tooltip == tooltipFor.tooltip) tooltipFor = hinted;
            if (hinted != tooltipFor)
            {
                tooltipFor = hinted;
                tooltipSince = Time.unscaledTime;
                tooltipBox.style.display = DisplayStyle.None;
                return;
            }
            if (hinted == null || Time.unscaledTime - tooltipSince < TOOLTIP_DELAY) return;
            tooltipBox.text = hinted.tooltip;
            tooltipBox.style.display = DisplayStyle.Flex;
            // beside the pointer, below and to the right, kept inside the screen
            var root = doc.rootVisualElement;
            var at = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(pos.x, Screen.height - pos.y));
            float w = tooltipBox.resolvedStyle.width, h = tooltipBox.resolvedStyle.height;
            float W = root.resolvedStyle.width, H = root.resolvedStyle.height;
            float x = at.x + 14, y = at.y + 18;
            if (!float.IsNaN(w) && x + w > W - 4) x = Mathf.Max(4, at.x - w - 10);
            if (!float.IsNaN(h) && y + h > H - 4) y = Mathf.Max(4, at.y - h - 10);
            tooltipBox.style.left = x;
            tooltipBox.style.top = y;
        }

        void HideTooltip()
        {
            tooltipFor = null;
            if (tooltipBox != null && tooltipBox.style.display != DisplayStyle.None) tooltipBox.style.display = DisplayStyle.None;
        }
    }
}
