using System;
using System.Drawing;
using System.Linq;
using System.Numerics;
using System.Reflection;
using ExileCore2.Shared.Nodes;
using Hexa.NET.ImGui;
using UiHelpers = SquirrelUi;

// House-shell settings window (sidebar + content, pill toggles, custom sliders),
// adapted from SquirrelStash / ConquerorHelper. Writes go straight back into the
// same settings nodes, so a saved settings.json stays readable and the plugin
// reads the same values as before.
namespace IncursionHelper;

public partial class IncursionHelper
{
    private int _settingsTab;

    private static readonly string[] SettingsTabs = ["General", "Pedestals", "Rewards", "Colours"];

    private string PluginVersion() =>
        typeof(IncursionHelper).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "Plugin.Version")?.Value
        ?? typeof(IncursionHelper).Assembly.GetName().Version?.ToString(2) ?? "";

    public override void DrawSettings()
    {
        UiHelpers.PushSettingsStyle();
        // Every row in this panel positions itself, so the window's ItemSpacing.y
        // is pure double spacing on top of the row heights. Horizontal spacing
        // stays as the house style set it (help markers, colour pickers).
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 0));
        try
        {
            if (ImGui.BeginChild("##ihSide", new Vector2(140, 0), ImGuiChildFlags.None, ImGuiWindowFlags.None))
            {
                for (var i = 0; i < SettingsTabs.Length; i++)
                {
                    if (UiHelpers.SidebarRow(SettingsTabs[i], null, _settingsTab == i, "ih" + i, 0))
                        _settingsTab = i;
                }
            }
            ImGui.EndChild();
            ImGui.SameLine();

            if (ImGui.BeginChild("##ihMain", new Vector2(0, 0), ImGuiChildFlags.Borders, ImGuiWindowFlags.None))
            {
                UiHelpers.HouseHeader("IncursionHelper", PluginVersion());
                switch (_settingsTab)
                {
                    case 1: DrawPedestalsTab(); break;
                    case 2: DrawRewardsTab(); break;
                    case 3: DrawColoursTab(); break;
                    default: DrawGeneralTab(); break;
                }
            }
            ImGui.EndChild();
        }
        finally
        {
            ImGui.PopStyleVar(1);
            UiHelpers.PopSettingsStyle();
        }
    }

    private void DrawGeneralTab()
    {
        UiHelpers.SectionHeader("Plugin");
        ToggleRow("Enable", Settings.Enable, "enable", "Turns every IncursionHelper overlay on or off.");

        UiHelpers.SectionHeader("Counter");
        ToggleRow("Show encounter phase", Settings.ShowEncounterPhase, "phase",
            "Append open / boss / elevator state to the Incursion counter.");

        UiHelpers.SectionHeader("Hover");
        ToggleRow("Auto-hide on hover", Settings.AutoHideOnHover, "autohide",
            "Hide a tile or card label only where the game tooltip covers it. Upgrade lines always stay.");
    }

    private void DrawPedestalsTab()
    {
        UiHelpers.SectionHeader("Discs");
        ToggleRow("Show circles", Settings.ShowCircles, "circles",
            "Draw a ring and fill around each pedestal.");
        FloatNodeRow(Settings.CircleRadius, "Circle radius", "radius",
            "Ring radius in pixels around the pedestal.");
        HouseRows.NodeSlider(Settings.CircleThickness, "Circle thickness", "thickness",
            "Ring stroke width in pixels.");
        ToggleRow("Show numbers", Settings.ShowNumbers, "numbers",
            "Draw the activation number inside each disc.");
        FloatNodeRow(Settings.NumberScale, "Number scale", "numscale",
            "Scale of the pedestal number text.");

        UiHelpers.SectionHeader("Links");
        ToggleRow("Show connections", Settings.ShowConnections, "links",
            "Draw the link chain between pedestals.");
        ToggleRow("Animate pedestals", Settings.AnimatePedestals, "anim",
            "Marching dashes along the next link and along temple upgrade flows.");
    }

    private void DrawRewardsTab()
    {
        UiHelpers.SectionHeader("Benches");
        ToggleRow("Show rewards", Settings.ShowRewards, "rewards",
            "Label reward benches (corruption altar, gemcutter) in the temple.");
        FloatNodeRow(Settings.RewardTextScale, "Text scale", "rewardscale",
            "Scale of the reward title and description text.");

        UiHelpers.SectionHeader("Text colours");
        ColourRow(Settings.RewardTitleColor, "Title colour", "rewardtitle");
        ColourRow(Settings.RewardDescColor, "Description colour", "rewarddesc");
    }

    private void DrawColoursTab()
    {
        UiHelpers.SectionHeader("Pedestal states");
        ColourRow(Settings.ActivatedColor, "Activated", "activated");
        ColourRow(Settings.QueuedColor, "Queued", "queued");
        ColourRow(Settings.NextUpColor, "Next up pill", "nextup");
        ColourRow(Settings.NotActivatedColor, "Not activated", "todo");
        ColourRow(Settings.NumberColor, "Number text", "number");

        UiHelpers.SectionHeader("Upgrades");
        ToggleRow("Multi-colour upgrades", Settings.UseMultiColorUpgrades, "multi",
            "Give each upgrade chain its own colour on the temple board.");
        ToggleRow("Show upgrade lines", Settings.ShowUpgradeLines, "upgradelines",
            "Draw a line from a room card to the tile it upgrades.");
    }

    private static void ToggleRow(string label, ToggleNode node, string id, string help = null)
    {
        var value = HouseRows.Toggle(label, node.Value, id, help);
        if (value != node.Value) node.Value = value;
    }

    private static void ColourRow(ColorNode node, string label, string id)
    {
        var c = node.Value;
        var v = new Vector4(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);
        var start = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(start + new Vector2(44, 3));
        ImGui.Text(label);
        ImGui.SetCursorScreenPos(start + new Vector2(270, 0));
        ImGui.SetNextItemWidth(220);
        if (ImGui.ColorEdit4("##" + id, ref v, ImGuiColorEditFlags.AlphaBar))
            node.Value = Color.FromArgb((int)(v.W * 255), (int)(v.X * 255), (int)(v.Y * 255), (int)(v.Z * 255));
        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + ImGui.GetTextLineHeight() + 8));
    }

    // Float brother of HouseRows.IntSlider: same grid (label at x=44, track at
    // x=270, value in the 44px right gutter), one decimal, click the value to
    // type it. HouseRows only carries the int slider.
    private static string _floatSliderEditingId;
    private static bool _floatSliderFocus;

    private static void FloatNodeRow(RangeNode<float> node, string label, string id, string help = null)
    {
        var value = node.Value;
        FloatSlider(label, ref value, node.Min, node.Max, id, help);
        if (Math.Abs(value - node.Value) > 0.0001f) node.Value = value;
    }

    private static void FloatSlider(string label, ref float value, float min, float max, string id, string help)
    {
        var start = ImGui.GetCursorScreenPos();
        float lineH = ImGui.GetTextLineHeight();
        float h = lineH + 8f;
        float w = ImGui.GetContentRegionAvail().X;
        float valueRight = w - 44f;
        const float trackStart = 270f;
        float valueColumnW = ImGui.CalcTextSize(Math.Max(Math.Abs(min), Math.Abs(max)).ToString("0.0")).X;
        float trackEnd = Math.Max(trackStart, valueRight - valueColumnW - 12f);
        float trackY = start.Y + h * 0.5f;

        ImGui.SetCursorScreenPos(start + new Vector2(trackStart, 0f));
        ImGui.InvisibleButton("##ih_fslider_" + id, new Vector2(Math.Max(1f, trackEnd - trackStart), h));
        bool active = ImGui.IsItemActive();
        bool hovered = ImGui.IsItemHovered();

        var text = value.ToString("0.0");
        var textSize = ImGui.CalcTextSize(text);
        var textPos = new Vector2(start.X + valueRight - textSize.X, start.Y + (h - lineH) * 0.5f);
        bool editing = _floatSliderEditingId == id;

        if (!editing
            && ImGui.IsMouseHoveringRect(textPos - new Vector2(6f, 3f), textPos + textSize + new Vector2(6f, 3f))
            && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            _floatSliderEditingId = id;
            _floatSliderFocus = true;
            editing = true;
        }

        var dl = ImGui.GetWindowDrawList();
        uint accent = UiHelpers.U32(124, 92, 255, 255);
        uint trackCol = UiHelpers.U32(42, 46, 53, 255);
        uint labelCol = UiHelpers.U32(232, 235, 238, 255);
        uint valueCol = UiHelpers.U32(183, 174, 240, 255);

        float norm = max > min ? Math.Clamp((value - min) / (max - min), 0f, 1f) : 0f;
        float lineStart = start.X + trackStart;
        float lineEnd = start.X + trackEnd;
        float dotX = lineStart + norm * (lineEnd - lineStart);

        dl.AddText(new Vector2(start.X + 44f, start.Y + (h - lineH) * 0.5f), labelCol, label);
        var labelW = ImGui.CalcTextSize(label).X;
        if (help != null && 44f + labelW + 8f < trackStart - 8f)
        {
            ImGui.SetCursorScreenPos(new Vector2(start.X + 44f + labelW + 8f, start.Y + (h - lineH) * 0.5f));
            UiHelpers.HelpMarker(help);
        }
        dl.AddLine(new Vector2(lineStart, trackY), new Vector2(lineEnd, trackY), trackCol, 3f);
        if (dotX > lineStart)
            dl.AddLine(new Vector2(lineStart, trackY), new Vector2(dotX, trackY), accent, 3f);
        dl.AddCircleFilled(new Vector2(dotX, trackY), hovered || active ? 6.5f : 5.5f,
            UiHelpers.U32(255, 255, 255, 255));
        if (!editing) dl.AddText(textPos, valueCol, text);

        if (editing)
        {
            ImGui.SetCursorScreenPos(new Vector2(start.X + valueRight - 64f, start.Y + (h - lineH) * 0.5f - 2f));
            ImGui.SetNextItemWidth(64f);
            bool justOpened = false;
            if (_floatSliderFocus)
            {
                ImGui.SetKeyboardFocusHere();
                _floatSliderFocus = false;
                justOpened = true;
            }
            float editValue = value;
            bool enter = ImGui.InputFloat("##ih_fedit_" + id, ref editValue, 0f, 0f, "%.1f",
                ImGuiInputTextFlags.EnterReturnsTrue);
            value = Math.Clamp((float)Math.Round((double)editValue, 1), min, max);
            if (enter || (!justOpened && ImGui.IsItemDeactivated()))
            {
                value = Math.Clamp((float)Math.Round((double)editValue, 1), min, max);
                _floatSliderEditingId = null;
            }
        }
        else if (active && max > min && lineEnd > lineStart)
        {
            float mx = ImGui.GetMousePos().X;
            float nn = Math.Clamp((mx - lineStart) / (lineEnd - lineStart), 0f, 1f);
            value = Math.Clamp((float)Math.Round((double)(min + nn * (max - min)), 1), min, max);
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + h));
    }
}
