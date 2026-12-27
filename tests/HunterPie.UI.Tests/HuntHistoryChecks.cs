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
            Set(m, "Damage", new[] { 34410, 28870, 21260, 11830, 3630 }[i]);
            return m;
        }).ToArray();
        Set(party, "Members", members);
        using (var tracker = new QuestTrackerService { Archive = archive })
        {
            tracker.InitializeAsync(context).GetAwaiter().GetResult();
            Raise(game, "OnQuestStart", quest);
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
        body.Navigate(6);
        pump();
        Check(body.Workspace.Content is HuntHistoryView, "history navigation");
        var view = new HuntHistoryView(type, archive);
        body.Workspace.Content = view;
        pump();
        Until(() => view.Ring.Children.Count == 5, "one arc per contributor");
        var empty = h with { Name = "Balahara", Ended = h.Ended.AddMinutes(12), Result = QuestStatus.Quit, Members = [], Seconds = 0 };
        archive.Append(type, empty).Wait();
        Until(() => view.Hunts.Items.Count == 2, "refresh on hunt end");
        view.Hunts.SelectedIndex = 0;
        Check(view.Ring.Children.Count == 0 && empty.Dps(0) == 0 && empty.Share(0) == 0, "empty hunt");
        view.Search.Text = "hunter b";
        Check(view.Hunts.Items.Count == 1 && view.Rows.Children.Count == 11, "member filter preserves team");
        view.Search.Clear();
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
        body.Navigate(0);
        pump();
        foreach (var file in dir.GetFiles()) file.Delete();
        dir.Delete();
    }
}
