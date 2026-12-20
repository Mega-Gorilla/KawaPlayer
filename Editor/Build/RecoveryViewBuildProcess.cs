using UnityEngine;
using UnityEngine.UI;
using Yamadev.YamaStream.UI;

namespace Yamadev.YamaStream.Editor
{
  // Build the optional controls into the scene before RegisterEvent wires
  // the buttons. Worlds with recovery off need no additional UI objects.
  internal class RecoveryViewBuildProcess : IYamaPlayerBuildProcess
  {
    public int callbackOrder => -8100;

    public void Process()
    {
      foreach (var ui in Object.FindObjectsByType<UIController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
      {
        var controller = ui.GetProgramVariable("_controller") as Controller;
        var details = ui.GetProgramVariable("_errorDetailsButton") as Button;
        var status = ui.GetProgramVariable("_statusMessageText") as Text;
        if (!controller || !details || !status || !(bool)controller.GetProgramVariable("_skipFailedTracks")) continue;
        if (ui.GetProgramVariable("_recoveryPanel") as GameObject) continue;

        // Keep the controls beside ErrorActions, below dialogs and menus.
        var actions = details.transform.parent;
        var panel = Box(actions.parent, "PlaybackRecovery", 0, 0, 860, 230);
        panel.SetSiblingIndex(actions.GetSiblingIndex() + 1);
        panel.gameObject.AddComponent<Image>().color = new Color32(17, 23, 32, 240);
        ui.SetProgramVariable("_recoveryPanel", panel.gameObject);
        ui.SetProgramVariable("_recoveryMessage", Label(panel, status.font, 792, 96, 28));

        var line = Box(panel, "Time", 0, -19, 780, 5);
        line.gameObject.AddComponent<Image>().color = new Color32(78, 87, 96, 255);
        var fill = Box(line, "Remaining", 0, 0, 780, 5);
        fill.anchorMin = fill.anchorMax = fill.pivot = new Vector2(0, 0.5f);
        fill.gameObject.AddComponent<Image>().color = new Color32(99, 223, 199, 255);
        ui.SetProgramVariable("_recoveryFill", fill);

        ButtonFor(ui, panel, status.font, "_recoveryAction", -151, -66, 286);
        ButtonFor(ui, panel, status.font, "_recoveryDetails", 151, -66, 286);
        ButtonFor(ui, panel, status.font, "_recoveryRoster", 0, 99, 792);
        panel.gameObject.SetActive(false);
      }
    }

    private static RectTransform Box(Transform parent, string name, float x, float y, float width, float height)
    {
      var obj = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
      var rect = (RectTransform)obj.transform;
      rect.SetParent(parent, false);
      rect.sizeDelta = new Vector2(width, height);
      rect.anchoredPosition = new Vector2(x, y);
      return rect;
    }

    private static Text Label(Transform parent, Font font, float width, float height, int size)
    {
      var label = Box(parent, "Label", 0, 0, width, height).gameObject.AddComponent<Text>();
      label.font = font;
      label.fontSize = size;
      label.alignment = TextAnchor.MiddleCenter;
      label.resizeTextForBestFit = true;
      label.resizeTextMinSize = 15;
      label.resizeTextMaxSize = size;
      label.supportRichText = false;
      label.raycastTarget = false;
      return label;
    }

    private static void ButtonFor(UIController ui, RectTransform parent, Font font, string field, float x, float y, float width)
    {
      var box = Box(parent, field, x, y, width, 56);
      var background = box.gameObject.AddComponent<Image>();
      background.color = new Color32(49, 66, 83, 255);
      var button = box.gameObject.AddComponent<Button>();
      button.targetGraphic = background;
      ui.SetProgramVariable(field, button);
      ui.SetProgramVariable(field + "Label", Label(box, font, width - 18, 52, 24));
    }
  }
}
