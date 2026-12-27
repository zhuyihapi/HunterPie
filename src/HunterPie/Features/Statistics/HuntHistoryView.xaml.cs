using HunterPie.Core.Client;
using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Game.Entity.Game.Quest;
using HunterPie.Core.Game.Enums;
using HunterPie.Features.Statistics.Services;
using HunterPie.UI.Architecture.Converters;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace HunterPie.Features.Statistics;

public partial class HuntHistoryView : UserControl
{
    private static readonly string[] Texts = (System.IO.Path.GetFileNameWithoutExtension(ClientConfig.Config.Client.Language.Current)?.ToLowerInvariant() switch
    {
        "zh-cn" => "狩猎历史|全队伤害|成员|总伤害|占比|成功|失败|退出|已结束|暂无狩猎记录。完成狩猎后会自动保存在本机。|没有匹配的狩猎|未采集到伤害数据|无法读写本地记录|猎人|随从|支援猎人|搜索狩猎或成员|暂无时间采样",
        "zh-tw" => "狩獵歷史|全隊傷害|成員|總傷害|佔比|成功|失敗|退出|已結束|尚無紀錄。完成狩獵後會自動儲存。|無符合的狩獵|未取得傷害資料|無法存取紀錄|獵人|隨從|支援獵人|搜尋狩獵或成員|尚無時間取樣",
        "ja-jp" => "狩猟履歴|総ダメージ|メンバー|ダメージ|割合|成功|失敗|離脱|終了|完了した狩猟がここに表示されます。|該当なし|ダメージなし|履歴エラー|ハンター|オトモ|サポート|狩猟・メンバー検索|時系列データなし",
        "ko-kr" => "사냥 기록|팀 피해량|멤버|피해량|비율|성공|실패|이탈|종료|완료한 사냥이 여기에 표시됩니다.|결과 없음|피해 정보 없음|기록 오류|헌터|동반자|서포트|사냥 또는 멤버 검색|시간별 데이터 없음",
        "de-de" => "Jagdverlauf|Teamschaden|Team|Schaden|Anteil|Erfolg|Fehlschlag|Verlassen|Beendet|Hier erscheinen abgeschlossene Jagden.|Keine Treffer|Keine Schadensdaten|Verlauf nicht verfügbar|Jäger|Palico|Begleiter|Jagd oder Mitglied suchen|Keine Zeitreihe",
        "es-es" or "es-mx" => "Historial|Daño de equipo|Grupo|Daño|Cuota|Éxito|Fallo|Salida|Fin|Aquí aparecerán las cacerías terminadas.|Sin resultados|Daño no disponible|Historial no disponible|Cazador|Camarada|Apoyo|Buscar cacería o miembro|Sin datos temporales",
        "fr-fr" => "Historique|Dégâts du groupe|Équipe|Dégâts|Part|Succès|Échec|Départ|Fin|Les chasses terminées apparaîtront ici.|Aucun résultat|Dégâts indisponibles|Historique indisponible|Chasseur|Palico|Soutien|Chercher une chasse ou un membre|Pas de courbe disponible",
        "it-it" => "Cronologia|Danni squadra|Membri|Danni|Quota|Successo|Fallita|Uscita|Fine|Qui appariranno le cacce concluse.|Nessun risultato|Danni non disponibili|Cronologia non disponibile|Cacciatore|Compagno|Supporto|Cerca caccia o membro|Nessuna serie temporale",
        "pt-br" => "Histórico|Dano da equipe|Membros|Dano|Parte|Sucesso|Falha|Saída|Fim|As caçadas concluídas aparecerão aqui.|Sem resultados|Dano indisponível|Histórico indisponível|Caçador|Amigato|Apoio|Buscar caçada ou membro|Sem série temporal",
        "ru-ru" => "История охот|Урон группы|Группа|Урон|Доля|Успех|Провал|Выход|Конец|Здесь появятся завершённые охоты.|Нет совпадений|Нет данных об уроне|История недоступна|Охотник|Палико|Помощник|Найти охоту или участника|Нет данных графика",
        _ => "Hunt history|Team damage|Members|Damage|Share|Cleared|Failed|Left|Ended|No hunts yet. Completed hunts will appear here.|No matches|Damage unavailable|Local history unavailable|Hunter|Pet|Companion|Search hunts or members|No timeline recorded"
    }).Split('|');

    internal static string Label => Texts[0];
    private static readonly string[] Colors = ["#EEB65E", "#54C6B4", "#769CF5", "#E77F98", "#AC91E6", "#7DBA77", "#DA8651", "#64BBDD"];
    private readonly GameProcessType _game;
    private readonly HuntArchive _archive;
    private Entry[] _entries = [];
    private int _version;
    private bool HideNames => ClientConfigHelper.GetOverlayConfigFrom(_game).DamageMeterWidget.ShouldBlurNames.Value;

    private sealed record Entry(Hunt Hunt)
    {
        public string Title => string.IsNullOrWhiteSpace(Hunt.Name) ? $"#{Hunt.Id}" : Hunt.Name;
        public string Result => Texts[Hunt.Result switch { QuestStatus.Success => 5, QuestStatus.Fail => 6, QuestStatus.Quit => 7, _ => 8 }];
        public string Duration => Hunt.Seconds > 0 ? $"{Math.Floor(Hunt.Seconds / 60):00}:{Math.Floor(Hunt.Seconds % 60):00}" : "—";
        public string Caption => $"{Hunt.Ended.LocalDateTime:MM/dd HH:mm}    ·    {Duration}    ·    {Result}";
    }

    internal HuntHistoryView(GameProcessType game, HuntArchive? archive = null)
    {
        _game = game;
        _archive = archive ?? HuntArchive.Local;
        InitializeComponent();
        Heading.Text = Label;
        SetupPlot();
        SizeChanged += (_, _) =>
        {
            bool narrow = ActualWidth < 760;
            Compact.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
            Hunts.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        };
        Hint.Text = Texts[16];
        CountLabel.Text = Texts[2];
        Search.TextChanged += (_, _) => Filter();
        Hunts.SelectionChanged += (_, _) => { if (Hunts.SelectedItem is Entry entry) Show(entry); };
        Loaded += (_, _) => { _archive.Changed += Updated; Reload(); };
        Unloaded += (_, _) => { _archive.Changed -= Updated; _version++; };
    }

    private void Updated(GameProcessType game)
    {
        if (game == _game) Dispatcher.InvokeAsync(() => { if (IsLoaded) Reload(); });
    }

    private async void Reload()
    {
        int version = ++_version;
        try
        {
            var hunts = await _archive.LoadAsync(_game);
            if (version != _version) return;
            _entries = hunts.Select(h => new Entry(h)).ToArray();
            Warning.Text = _archive.WriteFailed ? Texts[12] : "";
            Filter();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Warning.Text = Texts[12];
        }
    }

    private void Filter()
    {
        Hint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        string term = Search.Text.Trim();
        bool Match(string value) => value.Contains(term, StringComparison.CurrentCultureIgnoreCase);
        var matches = _entries.Where(e => Match(e.Title) || Match(e.Caption) || Match(e.Hunt.Id.ToString()) ||
            (!HideNames && e.Hunt.Members.Any(m => Match(m.Name)))).ToArray();
        var previous = (Hunts.SelectedItem as Entry)?.Hunt.Ended;
        Hunts.ItemsSource = matches;
        Body.Visibility = matches.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Empty.Text = matches.Length > 0 ? "" : Texts[_entries.Length == 0 ? 9 : 10];
        Hunts.SelectedItem = matches.FirstOrDefault(e => e.Hunt.Ended == previous) ?? matches.FirstOrDefault();
    }

    private void Show(Entry entry)
    {
        var h = entry.Hunt;
        DrawPlot();
        Result.Text = $"{entry.Result}    ·    {h.Ended.LocalDateTime:g}";
        Title.Text = entry.Title;
        Metadata.Text = $"★ {h.Stars}      ◷ {entry.Duration}      ☠ {h.Deaths}      #{h.Id}";
        Total.Text = h.Total > 0 ? h.Total.ToString("N0") : "—";
        TotalLabel.Text = Texts[1] + (h.Seconds > 0 && h.Total > 0 ? $"     /     {h.Dps(h.Total):N1} DPS" : "");
        Count.Text = h.Members.Length.ToString();
        Ring.Children.Clear();
        Rows.Children.Clear();
        if (h.Total == 0) Rows.Children.Add(new TextBlock { Text = Texts[11], Margin = new Thickness(0,0,0,12) });
        Rows.Children.Add(Row(Texts[2], Texts[3], "DPS", Texts[4]));
        double start = 0;
        int index = 0;
        foreach (var member in h.Members)
        {
            var color = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Colors[index++ % Colors.Length]));
            string role = Texts[member.Type switch { MemberType.Pet => 14, MemberType.Companion => 15, _ => 13 }];
            string name = HideNames || string.IsNullOrWhiteSpace(member.Name) ? $"{role} {index}" : member.Name;
            if (member.Type != MemberType.Player && !HideNames && !string.IsNullOrWhiteSpace(member.Name))
                name += " · " + role;
            if (member.Self) name = "◆  " + name;
            double share = h.Share(member.Damage);
            string label = h.Total > 0 ? share.ToString("P1") : "—";
            var row = Row(name, member.Damage.ToString("N0"), h.Seconds > 0 ? h.Dps(member.Damage).ToString("N1") : "—", label);
            row.Margin = new Thickness(0,16,0,6);
            row.ToolTip = $"{name}   ·   {role}   ·   {member.Weapon}";
            var badge = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(7),
                HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(color.Color) { Opacity = .18 } };
            row.Children.Add(badge);
            var icon = member.Type == MemberType.Pet ? TryFindResource("ICON_PALICO_YELLOW") as ImageSource
                : new WeaponToIconConverter().Convert(member.Weapon, typeof(ImageSource), null, CultureInfo.CurrentCulture) as ImageSource;
            FrameworkElement symbol = icon == null
                ? new TextBlock { Text = "◆", Foreground = color, TextAlignment = TextAlignment.Center }
                : new Image { Source = icon };
            symbol.HorizontalAlignment = HorizontalAlignment.Left;
            symbol.VerticalAlignment = VerticalAlignment.Center;
            symbol.Width = 22;
            symbol.Margin = new Thickness(4,0,0,0);
            row.Children.Add(symbol);
            Rows.Children.Add(row);
            var bar = new Grid { Height = 5 };
            bar.ColumnDefinitions.Add(new() { Width = new GridLength(share, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new() { Width = new GridLength(1 - share, GridUnitType.Star) });
            bar.Children.Add(new Border { Background = color, CornerRadius = new CornerRadius(3) });
            var track = new Border { Child = bar, CornerRadius = new CornerRadius(3) };
            track.SetResourceReference(Border.BackgroundProperty, "Brushes.HunterPie.Border");
            Rows.Children.Add(track);
            if (share <= 0) continue;
            Point At(double fraction) => new(74 + 62 * Math.Sin(fraction * Math.Tau), 74 - 62 * Math.Cos(fraction * Math.Tau));
            double extent = Math.Min(share, .999999) - Math.Min(.005, share * .1);
            var arc = new ArcSegment(At(start + extent), new Size(62,62), 0, extent > .5, SweepDirection.Clockwise, true);
            var path = new Path { Stroke = color, StrokeThickness = 15, ToolTip = $"{name}   {label}",
                Data = new PathGeometry([new PathFigure(At(start), [arc], false)]) };
            Ring.Children.Add(path);
            start += share;
        }
    }

    private static Grid Row(params string[] cells)
    {
        var grid = new Grid();
        for (int i = 0; i < cells.Length; i++)
        {
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(i == 0 ? 2 : 1, GridUnitType.Star) });
            var text = new TextBlock { Text = cells[i], TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center, TextAlignment = i == 0 ? TextAlignment.Left : TextAlignment.Right,
                Margin = new Thickness(i == 0 ? 40 : 0,0,0,0), FontWeight = i == 1 ? FontWeights.SemiBold : FontWeights.Normal };
            Grid.SetColumn(text, i);
            grid.Children.Add(text);
        }
        return grid;
    }
}
