using HunterPie.Core.Client;
using System.IO;

namespace HunterPie.UI.Main.Views;

internal static class StudioText
{
    private static readonly string[] Labels = (Path.GetFileNameWithoutExtension(ClientConfig.Config.Client.Language.Current)?.ToLowerInvariant() switch
    {
        "zh-cn" => "概览|布局编辑|组件|外观|诊断|设置|搜索|应用|放弃更改|重置|锁定|显示|吸附|缩放|透明度|保存|载入|背景|紧凑|减少动态效果|跟随|等待游戏连接|复制|默认|已修改|预览",
        "zh-tw" => "概覽|配置編輯|元件|外觀|診斷|設定|搜尋|套用|捨棄變更|重設|鎖定|顯示|吸附|縮放|透明度|儲存|載入|背景|緊湊|減少動態效果|跟隨|等待遊戲連線|複製|預設|已修改|預覽",
        "ja-jp" => "概要|レイアウト|ウィジェット|外観|診断|設定|検索|適用|破棄|リセット|ロック|表示|スナップ|倍率|不透明度|保存|読込|背景|コンパクト|動きを減らす|追従|ゲーム接続待ち|コピー|既定|変更済み|プレビュー",
        "ko-kr" => "개요|레이아웃|위젯|모양|진단|설정|검색|적용|취소|초기화|잠금|표시|맞춤|배율|불투명도|저장|로드|배경|간결하게|동작 줄이기|따라가기|게임 연결 대기|복사|기본값|변경됨|미리 보기",
        "de-de" => "Übersicht|Layout|Widgets|Darstellung|Diagnose|Optionen|Suche|Übernehmen|Verwerfen|Zurücksetzen|Sperren|Sichtbar|Einrasten|Skalierung|Deckkraft|Speichern|Laden|Hintergrund|Kompakt|Weniger Bewegung|Folgen|Warte auf Spiel|Kopieren|Standard|Geändert|Vorschau",
        "es-es" or "es-mx" => "Resumen|Diseño|Widgets|Apariencia|Diagnóstico|Ajustes|Buscar|Aplicar|Descartar|Restablecer|Bloquear|Visible|Ajustar|Escala|Opacidad|Guardar|Cargar|Fondo|Compacto|Reducir movimiento|Seguir|Esperando el juego|Copiar|Predeterminado|Modificado|Vista previa",
        "fr-fr" => "Aperçu|Disposition|Widgets|Apparence|Diagnostic|Paramètres|Chercher|Appliquer|Annuler|Réinitialiser|Verrouiller|Visible|Aimantation|Échelle|Opacité|Enregistrer|Charger|Fond|Compact|Réduire les animations|Suivre|En attente du jeu|Copier|Défaut|Modifié|Aperçu",
        "it-it" => "Panoramica|Layout|Widget|Aspetto|Diagnostica|Impostazioni|Cerca|Applica|Annulla|Ripristina|Blocca|Visibile|Aggancia|Scala|Opacità|Salva|Carica|Sfondo|Compatto|Riduci movimento|Segui|In attesa del gioco|Copia|Predefinito|Modificato|Anteprima",
        "pt-br" => "Visão geral|Layout|Widgets|Aparência|Diagnóstico|Configurações|Buscar|Aplicar|Descartar|Redefinir|Bloquear|Visível|Encaixar|Escala|Opacidade|Salvar|Carregar|Fundo|Compacto|Reduzir movimento|Seguir|Aguardando jogo|Copiar|Padrão|Modificado|Prévia",
        "ru-ru" => "Обзор|Макет|Виджеты|Оформление|Диагностика|Настройки|Поиск|Применить|Отменить|Сбросить|Закрепить|Показать|Привязка|Масштаб|Непрозрачность|Сохранить|Открыть|Фон|Компактный|Меньше движения|Следить|Ожидание игры|Копировать|Стандарт|Изменено|Просмотр",
        _ => "Overview|Layout|Widgets|Appearance|Diagnostics|Settings|Search|Apply|Discard|Reset|Lock|Visible|Snap|Scale|Opacity|Save|Load|Background|Compact|Reduced motion|Follow|Waiting for game|Copy|Default|Modified|Preview"
    }).Split('|');

    public static string T(int index) => Labels[index];
}
