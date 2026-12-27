using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Domain.Process.Entity;
using HunterPie.Core.Game;
using HunterPie.Core.Game.Entity.Game;
using HunterPie.Core.Game.Entity.Game.Quest;
using HunterPie.Core.Game.Entity.Party;
using HunterPie.Core.Game.Entity.Player;
using HunterPie.Core.Game.Enums;
using HunterPie.Core.Game.Events;
using HunterPie.Features.Statistics;
using HunterPie.Features.Statistics.Services;
using HunterPie.UI.Main.Views;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static partial class Program
{
    private static void CheckHuntHistory(MainBodyView body, Action pump)
    {
        static T Mock<T>() where T : class => DispatchProxy.Create<T, WidgetSource>();
        static WidgetSource Data(object obj) => (WidgetSource)obj;
        static void Set(object obj, string name, object value) => Data(obj).Values["get_" + name] = value;
        static void Raise(object obj, string name, object arg) => Data(obj).Events[name].DynamicInvoke(obj, arg);

        var dir = Directory.CreateTempSubdirectory();
        var archive = new HuntArchive(dir.FullName);
        var game = Mock<IGame>();
        var party = Mock<IParty>();
        var player = Mock<IPlayer>();
        var process = Mock<IGameProcess>();
        var context = Mock<IContext>();
        var quest = Mock<IQuest>();
        var type = GameProcessType.MonsterHunterWilds;
        Set(process, "Type", type);
        Set(context, "Process", process);
        Set(context, "Game", game);
        Set(game, "Player", player);
        Set(player, "Party", party);
        Set(quest, "Name", "Rey Dau");
        Set(quest, "Id", 128);
        Set(quest, "Stars", 7);
        var members = Enumerable.Range(0, 5).Select(i =>
        {
            var m = Mock<IPartyMember>();
            Set(m, "Name", "Hunter " + (char)('A' + i));
            Set(m, "Slot", i);
            Set(m, "IsMyself", i == 0);
            Set(m, "Weapon", new[] { Weapon.Longsword, Weapon.Bow, Weapon.Hammer, Weapon.DualBlades, Weapon.None }[i]);
            Set(m, "Type", i == 4 ? MemberType.Pet : MemberType.Player);
            Set(m, "Damage", 0);
            return m;
        }).ToArray();
        Set(party, "Members", members);
        using (var tracker = new QuestTrackerService { Archive = archive })
        {
            tracker.InitializeAsync(context).GetAwaiter().GetResult();
            Raise(game, "OnQuestStart", quest);
            int[] totals = [34410, 28870, 21260, 11830, 3630];
            for (int tick = 1; tick <= 250; tick++)
            {
                for (int j = 0; j < members.Length; j++)
                {
                    double progress = (tick + 5 * Math.Sin(tick * Math.PI / 25) + 2 * Math.Sin(tick * Math.PI / 10 + j)) / 250;
                    Set(members[j], "Damage", tick == 250 ? totals[j] : Math.Clamp((int)(totals[j] * progress), 0, totals[j]));
                    Raise(members[j], "OnDamageDealt", members[j]);
                }
                Raise(game, "OnTimeElapsedChange", new TimeElapsedChangeEventArgs(false, tick * 2));
            }
            Set(members[1], "Damage", 0);
            Raise(members[1], "OnDamageDealt", members[1]);
            Raise(party, "OnMemberLeave", members[1]);
            var end = new QuestEndEventArgs(quest, QuestStatus.Success, 500);
            Raise(game, "OnQuestEnd", end);
            Raise(game, "OnQuestEnd", end);
        }
        Check(Data(game).Events.Values.All(e => e == null) && members.All(m => Data(m).Events.Values.All(e => e == null)), "hunt handlers detached");
        var h = new HuntArchive(dir.FullName).LoadAsync(type).GetAwaiter().GetResult().Single();
        Check(h.Total == 100000 && h.Dps(h.Total) == 200 && h.Members.Length == 5 && h.Members[1].Damage == 28870,
            "all contributions survive counter reset, departure and archive reload");
        Check(archive.LoadAsync(GameProcessType.MonsterHunterRise).Result.Length == 0, "separate hunt archives");
        Check(h.Timeline.Length == 251 && h.Timeline[^1].Values.Sum() == h.Total, "team timeline survives reload and departure");
        var dps = HuntHistoryView.Series(h.Timeline, h.Members.Length, true);
        Check(Math.Abs(dps[0][15] - (h.Timeline[15].Values.Sum() - h.Timeline[10].Values.Sum()) / 10.0) < .001, "rolling team DPS");
        body.Navigate(6);
        pump();
        Check(body.Workspace.Content is HuntHistoryView, "history navigation");
        bool confirm = false;
        var view = new HuntHistoryView(type, archive) { ConfirmRemoval = _ => confirm };
        body.Workspace.Content = view;
        pump();
        Until(() => view.Ring.Children.Count == 5, "one arc per contributor");
        var empty = h with { Name = "Balahara", Ended = h.Ended.AddMinutes(12), Result = QuestStatus.Quit, Members = [], Seconds = 0, Timeline = null };
        archive.Append(type, empty).Wait();
        Until(() => view.Hunts.Items.Count == 2, "refresh on hunt end");
        view.Hunts.SelectedIndex = 0;
        Check(view.Ring.Children.Count == 0 && empty.Dps(0) == 0 && empty.Share(0) == 0, "empty hunt");
        Check(view.Plot.Visibility == Visibility.Collapsed, "old hunts have no fabricated curve");
        view.Search.Text = "hunter b";
        Check(view.Hunts.Items.Count == 1 && view.Rows.Children.Count == 11, "member filter preserves team");
        view.Search.Clear();
        pump();
        view.Mode.SelectedIndex = 1;
        view.Inspect(double.PositiveInfinity);
        Check(view.Readout.Text.Contains(h.Total.ToString("N0")), "cumulative curve ends at team total");
        view.Mode.SelectedIndex = 0;
        view.Compare.IsChecked = true;
        view.Compare.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        pump();
        Check(view.Plot.Children.OfType<System.Windows.Shapes.Polyline>().Count() == 6, "team and all five member curves");
        Check(view.Plot.ActualWidth < body.ActualWidth - 420, "chart fits detail panel");
        view.Inspect(view.Plot.ActualWidth * .68);
        pump();
        if (Environment.GetEnvironmentVariable("HUNTERPIE_STUDIO") == "1")
        {
            var bitmap = new RenderTargetBitmap((int)body.ActualWidth, (int)body.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(body);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(AppContext.BaseDirectory, "history.png"));
            encoder.Save(file);
        }
        void Click(System.Windows.Controls.Primitives.ButtonBase button) =>
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var box = Find<System.Windows.Controls.CheckBox>(view.Hunts);
        box.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, true);
        Click(box);
        Check(view.Remove.IsEnabled && view.All.IsChecked == null, "one selected row enables deletion");
        view.Search.Text = "Rey Dau";
        Check(!view.Remove.IsEnabled, "search clears previous selection");
        Click(view.All);
        Check(view.Remove.IsEnabled && view.All.IsChecked == true, "select all matching hunts");
        Click(view.Remove);
        Check(archive.LoadAsync(type).Result.Length == 2, "cancel deletion");
        confirm = true;
        Click(view.Remove);
        Until(() => view.Hunts.Items.Count == 0, "filtered delete");
        view.Search.Clear();
        Check(view.Hunts.Items.Count == 1 && !view.Remove.IsEnabled, "hidden hunt retained");
        view.Current.IsChecked = true;
        Click(view.Current);
        Click(view.Remove);
        Until(() => view.Hunts.Items.Count == 0, "delete current hunt");
        var appData = dir.CreateSubdirectory("AppData");
        var migrated = new HuntArchive(appData.FullName, dir.FullName);
        // An actual old-format file has no record IDs.
        var legacy = new { h.Ended, h.Id, h.Name, h.Stars, h.Result, h.Seconds, h.Deaths, h.Members, h.Timeline };
        string source = Path.Combine(dir.FullName, $"{type}.v1.json");
        string original = System.Text.Json.JsonSerializer.Serialize(new[] { legacy, legacy });
        File.WriteAllText(source, original);
        var old = migrated.LoadAsync(type).Result;
        Check(old.Length == 2 && old[0].RecordId != old[1].RecordId, "import duplicate timestamps with unique keys");
        var append = migrated.Append(type, empty);
        migrated.DeleteAsync(type, old.Select(row => row.RecordId).ToArray()).Wait();
        append.Wait();
        Check(migrated.LoadAsync(type).Result.Single().Name == empty.Name, "new hunt survives queued delete");
        migrated.DeleteAsync(type, migrated.LoadAsync(type).Result.Select(row => row.RecordId).ToArray()).Wait();
        Check(new HuntArchive(appData.FullName, dir.FullName).LoadAsync(type).Result.Length == 0 &&
            File.ReadAllText(source) == original, "no reimport after clear and legacy preserved");
        foreach (var file in appData.GetFiles()) file.Delete();
        appData.Delete();
        body.Navigate(0);
        pump();
        foreach (var file in dir.GetFiles()) file.Delete();
        dir.Delete();
    }
}
