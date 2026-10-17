using Stagecraft.Runner.Picker;
using Stagecraft.Runner.Resolution;
using Stagecraft.Timeline;
using Xunit;

public class PickerTests
{
    [Fact]
    public void ProposeSelector_returns_simple_name_when_unique()
    {
        var btn = new UiaElementNode("Merge Into", "btnMerge", "Button", "Btn", new PixelRect(10, 10, 80, 30));
        var root = new UiaElementNode("clockt", "root", "Window", "Win", new PixelRect(0, 0, 800, 600),
            Children:
            [
                btn,
                new UiaElementNode("Cancel", "btnCancel", "Button", "Btn", new PixelRect(100, 10, 80, 30)),
            ]);

        var sel = SelectorProposer.ProposeSelector(btn, root);
        Assert.Equal("ui:\"Merge Into\"", sel);
    }

    [Fact]
    public void ProposeSelector_disambiguates_by_control_type_and_name_then_parent_then_index()
    {
        var tabWeb = new UiaElementNode("web", null, "TabItem", "Tab", new PixelRect(10, 10, 60, 24));
        var paneWeb = new UiaElementNode("web", null, "Pane", "Pane", new PixelRect(10, 50, 400, 300));
        var close1 = new UiaElementNode("Close", null, "Button", "Btn", new PixelRect(50, 12, 16, 16));
        var close2 = new UiaElementNode("Close", null, "Button", "Btn", new PixelRect(150, 12, 16, 16));
        var dupA = new UiaElementNode("Item", null, "ListItem", "LI", new PixelRect(20, 100, 100, 20));
        var dupB = new UiaElementNode("Item", null, "ListItem", "LI", new PixelRect(20, 125, 100, 20));

        var panelA = new UiaElementNode("Sidebar", "sidebar", "Group", "Grp", new PixelRect(0, 0, 200, 600), Children: [close1]);
        var panelB = new UiaElementNode("MainArea", "main", "Group", "Grp", new PixelRect(200, 0, 600, 600), Children: [close2, dupA, dupB]);

        var root = new UiaElementNode("clockt", "root", "Window", "Win", new PixelRect(0, 0, 800, 600),
            Children: [tabWeb, paneWeb, panelA, panelB]);

        // Disambiguated by type+name
        Assert.Equal("ui[type=TabItem, name=\"web\"]", SelectorProposer.ProposeSelector(tabWeb, root));

        // Disambiguated by unique parent
        Assert.Equal("ui:\"Sidebar\" > ui:\"Close\"", SelectorProposer.ProposeSelector(close1, root));

        // Disambiguated by 1-based #n index when parent also has multiple identical children
        Assert.Equal("ui[type=ListItem, name=\"Item\"] #2", SelectorProposer.ProposeSelector(dupB, root));
    }

    [Fact]
    public void MarkersFileEditor_upserts_sorts_and_formats_markers()
    {
        var initial = """
            marker @zebra = (100, 200)
            """;

        var updated = MarkersFileEditor.UpsertMarkerInContent(initial, "@alpha", "ui:\"web\"");
        var reupdated = MarkersFileEditor.UpsertMarkerInContent(updated, "zebra", "(120, 240)");

        Assert.Equal(
            "marker @alpha = ui:\"web\"\nmarker @zebra = (120, 240)\n",
            reupdated.Replace("\r\n", "\n", StringComparison.Ordinal));
    }
}
