using System.Windows.Automation;
using Droner.Core;
using WRect = System.Windows.Rect;

namespace Droner.Engine;

/// <summary>UI Automation: which control is under a point, and finding that control again later.</summary>
public static class Uia
{
    public static ElementInfo? At(int x, int y)
    {
        try
        {
            var el = AutomationElement.FromPoint(new System.Windows.Point(x, y));
            if (el == null) return null;
            var c = el.Current;
            var r = c.BoundingRectangle;
            if (r.IsEmpty || r.Width < 1 || r.Height < 1) return null;
            return new ElementInfo
            {
                Name = c.Name ?? "",
                AutomationId = c.AutomationId ?? "",
                ControlTypeId = c.ControlType?.Id ?? 0,
                ControlType = Friendly(c.ControlType),
                ClassName = c.ClassName ?? "",
                IsPassword = c.IsPassword,
                FracX = Math.Clamp((x - r.Left) / r.Width, 0, 1),
                FracY = Math.Clamp((y - r.Top) / r.Height, 0, 1),
                Width = (int)r.Width,
                Height = (int)r.Height,
            };
        }
        catch { return null; }
    }

    /// <summary>Is the box with the keyboard focus one that hides what's typed?</summary>
    public static bool FocusedIsPassword()
    {
        try { return AutomationElement.FocusedElement?.Current.IsPassword == true; }
        catch { return false; }
    }

    static string Friendly(ControlType? t) => t == null ? "" : t.ProgrammaticName.Replace("ControlType.", "").ToLowerInvariant() switch
    {
        "menuitem" => "menu item", "tabitem" => "tab", "listitem" => "list item", "treeitem" => "tree item",
        "checkbox" => "checkbox", "radiobutton" => "option", "splitbutton" => "button", "hyperlink" => "link",
        "edit" => "text box", "combobox" => "dropdown", "custom" or "pane" or "group" or "document" or "window" => "",
        var s => s,
    };

    /// <summary>Worth searching for: has a name or id, and isn't a big container (clicking a fraction of a big pane means little).</summary>
    public static bool Useful(ElementInfo? e, int windowArea)
    {
        if (e == null) return false;
        bool named = (e.Name.Length is > 0 and <= 80) || e.AutomationId.Length > 0;
        bool small = windowArea <= 0 || (double)e.Width * e.Height < windowArea * 0.25;
        return named && small;
    }

    public static bool Same(ElementInfo a, ElementInfo b) =>
        a.ControlTypeId == b.ControlTypeId && a.Name == b.Name &&
        (a.AutomationId.Length == 0 || b.AutomationId.Length == 0 || a.AutomationId == b.AutomationId);

    /// <summary>Finds the element in the window again; when several match, the one nearest the predicted point.</summary>
    public static WRect? Find(IntPtr hwnd, ElementInfo e, int px, int py, int timeoutMs, CancellationToken ct = default)
    {
        var task = Task.Run(() =>
        {
            try
            {
                var root = AutomationElement.FromHandle(hwnd);
                var conds = new List<Condition>();
                var type = ControlType.LookupById(e.ControlTypeId);
                if (type != null) conds.Add(new PropertyCondition(AutomationElement.ControlTypeProperty, type));
                if (e.Name.Length > 0) conds.Add(new PropertyCondition(AutomationElement.NameProperty, e.Name));
                if (e.AutomationId.Length > 0) conds.Add(new PropertyCondition(AutomationElement.AutomationIdProperty, e.AutomationId));
                Condition cond = conds.Count == 1 ? conds[0] : new AndCondition([.. conds]);
                WRect? best = null; double bestD = double.MaxValue;
                foreach (AutomationElement m in root.FindAll(TreeScope.Descendants, cond))
                {
                    var r = m.Current.BoundingRectangle;
                    if (r.IsEmpty || r.Width < 1 || m.Current.IsOffscreen) continue;
                    double cx = r.Left + r.Width * e.FracX - px, cy = r.Top + r.Height * e.FracY - py;
                    double d = cx * cx + cy * cy;
                    if (d < bestD) { bestD = d; best = r; }
                }
                return best;
            }
            catch { return (WRect?)null; }
        });
        return task.Wait(timeoutMs, ct) ? task.Result : null;
    }
}
