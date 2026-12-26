<?xml version="1.0" encoding="utf-8"?>
<!-- HunterPie/Localization also serves the online client. Keep its checkout intact. -->
<xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
  <xsl:output method="xml" encoding="utf-8" />
  <xsl:template match="@*|node()">
    <xsl:copy>
      <xsl:apply-templates select="@*|node()" />
    </xsl:copy>
  </xsl:template>

  <xsl:template match="Poogie | comment()[contains(., 'Poogie') or contains(., 'Hunt Export') or contains(., 'Account')]
      | *[@Id='PATCH_NOTES_STRING' or @Id='QUEST_STATISTICS_STRING' or starts-with(@Id,'CLIENT_HUNT_EXPORT_')]
      | *[@Id='CONFIGURATION_SYNC_AT_STRING' or @Id='DEV_POOGIE_API_HOST_STRING' or starts-with(@Id,'ACCOUNT_')]
      | *[@Id='DISCORD_RPC_STRING' or starts-with(@Id,'DRPC_')]
      | *[@Id='HUNTERPIE_IS_LATEST_VERSION' or @Id='HUNTERPIE_NOT_LATEST_VERSION']
      | *[@Id='HUNTERPIE_FETCH_FAILED_VERSION' or @Id='HUNTERPIE_FETCH_IN_PROGRESS_VERSION']
      | *[@Id='UPDATE_TITLE_STRING' or @Id='UPDATE_CONFIRMATION_DESCRIPTION_STRING']
      | *[starts-with(@Id,'ENABLE_SELF_UPDATE') or @Id='SUPPORTER_SECRET_TOKEN_STRING']
      | *[@Id='CONFIGURATION_GROUP_ACCOUNT' or @Id='CONFIGURATION_GROUP_SUPPORTER' or @Id='CONFIGURATION_GROUP_SELF_UPDATE']" />

  <!-- Old client settings absent from the English catalog used for runtime merging. -->
  <xsl:template match="Strings/Client/Settings/Setting[
          @Id='ENABLE_DIRECT_MESSAGE_NOTIFICATIONS_STRING' or @Id='ENABLE_PARTY_MESSAGE_NOTIFICATIONS_STRING'
       or @Id='ENABLE_SYSTEM_MESSAGE_NOTIFICATIONS_STRING' or @Id='ENABLE_SHOUTOUT_MESSAGE_NOTIFICATIONS_STRING'
       or @Id='ENABLE_QUEST_NOTIFICATIONS_STRING' or @Id='ENABLE_ABNORMALITY_NOTIFICATIONS_STRING'
       or @Id='ENABLE_WINDOWS_OVERLAY_STRING' or @Id='ENABLE_SEAMLESS_MODE_STRING'
       or @Id='ENABLE_RENDER_BEHIND_WINDOWS_STRING' or @Id='ENABLE_CLICK_THROUGH_STRING'
       or @Id='ENABLE_DISABLE_WHEN_UNFOCUSED_STRING' or @Id='ENABLE_HARDWARE_ACCELERATION_STRING'
       or @Id='ABNORMALITY_TRAY_MAX_SIZE_STRING']" />
  <!-- Add the offline recording preference to each generated settings catalog. -->
  <xsl:template match="Strings/Client/Settings">
    <xsl:copy>
      <xsl:apply-templates select="@*|node()" />
      <Setting Id="DEV_PROFILE_ALLOCATIONS_ON_DEBUG_START">
        <xsl:choose>
          <xsl:when test="/Strings/@lang='Simplified Chinese'">
            <xsl:attribute name="String">启动 Debug 时自动采样内存分配</xsl:attribute>
            <xsl:attribute name="Description">下次启动 Debug 录制时，自动采样内存分配 30 分钟。采样会增加 CPU 和磁盘开销。</xsl:attribute>
          </xsl:when>
          <xsl:when test="/Strings/@lang='Traditional Chinese'">
            <xsl:attribute name="String">啟動 Debug 時自動取樣記憶體配置</xsl:attribute>
            <xsl:attribute name="Description">下次啟動 Debug 錄製時，自動取樣記憶體配置 30 分鐘。取樣會增加 CPU 和磁碟負載。</xsl:attribute>
          </xsl:when>
          <xsl:when test="/Strings/@lang='German'">
            <xsl:attribute name="String">Speicherzuweisungen beim Debug-Start erfassen</xsl:attribute>
            <xsl:attribute name="Description">Erfasst ab der nächsten Debug-Aufzeichnung 30 Minuten lang Speicherzuweisungen. Dies erhöht die CPU- und Datenträgerlast.</xsl:attribute>
          </xsl:when>
          <xsl:when test="/Strings/@lang='Spanish' or /Strings/@lang='Latin American Spanish'">
            <xsl:attribute name="String">Analizar asignaciones al iniciar Debug</xsl:attribute>
            <xsl:attribute name="Description">Al iniciar la próxima grabación de Debug, se analizarán las asignaciones de memoria durante 30 minutos. Aumentará el uso de CPU y disco.</xsl:attribute>
          </xsl:when>
          <xsl:when test="/Strings/@lang='French'">
            <xsl:attribute name="String">Analyser les allocations au démarrage de Debug</xsl:attribute>
            <xsl:attribute name="Description">Analyse les allocations mémoire pendant les 30 premières minutes du prochain enregistrement Debug. Cette option sollicite davantage le processeur et le disque.</xsl:attribute>
          </xsl:when>
          <xsl:when test="/Strings/@lang='Italian'">
            <xsl:attribute name="String">Analizza le allocazioni all’avvio di Debug</xsl:attribute>
            <xsl:attribute name="Description">Analizza le allocazioni di memoria per i primi 30 minuti della prossima registrazione Debug. Aumenta il carico su CPU e disco.</xsl:attribute>
          </xsl:when>
          <xsl:when test="/Strings/@lang='Japanese'">
            <xsl:attribute name="String">Debug 開始時にメモリ割り当てを記録</xsl:attribute>
            <xsl:attribute name="Description">次回の Debug 記録開始時から 30 分間、メモリ割り当てをサンプリングします。CPU とディスクの負荷が増えます。</xsl:attribute>
          </xsl:when>
          <xsl:when test="/Strings/@lang='Korean'">
            <xsl:attribute name="String">Debug 시작 시 메모리 할당 샘플링</xsl:attribute>
            <xsl:attribute name="Description">다음 Debug 기록을 시작하면 30분 동안 메모리 할당을 샘플링합니다. CPU 및 디스크 사용량이 증가합니다.</xsl:attribute>
          </xsl:when>
          <xsl:when test="/Strings/@lang='Portuguese'">
            <xsl:attribute name="String">Analisar alocações ao iniciar o Debug</xsl:attribute>
            <xsl:attribute name="Description">Analisa as alocações de memória nos primeiros 30 minutos da próxima gravação de Debug. Isso aumenta o uso da CPU e do disco.</xsl:attribute>
          </xsl:when>
          <xsl:when test="/Strings/@lang='Русский'">
            <xsl:attribute name="String">Анализ выделения памяти при запуске Debug</xsl:attribute>
            <xsl:attribute name="Description">При следующем запуске записи Debug анализ выделения памяти будет идти 30 минут. Это повысит нагрузку на процессор и диск.</xsl:attribute>
          </xsl:when>
          <xsl:otherwise>
            <xsl:attribute name="String">Profile allocations when Debug starts</xsl:attribute>
            <xsl:attribute name="Description">Sample memory allocations for the first 30 minutes of the next Debug recording. This increases CPU and disk usage.</xsl:attribute>
          </xsl:otherwise>
        </xsl:choose>
      </Setting>
      <xsl:choose>
        <xsl:when test="/Strings/@lang='Simplified Chinese'">
          <Setting Id="DEV_TRACE_HUD_GAPS" String="追踪 HUD 刷新间隔" Description="从下次 Debug 录制开始，记录 HUD 刷新延迟。常规性能对比时请关闭此选项和内存分配采样。" />
          <Setting Id="DEV_HUD_TRACE_OVERRIDE" String="环境变量强制开启 HUD 追踪" />
          <Setting Id="DEV_HUD_TRACE_ON" String="HUD 追踪已开启" />
          <Setting Id="DEV_HUD_TRACE_OFF" String="HUD 追踪已关闭" />
          <Setting Id="DEV_ALLOCATIONS_ON" String="内存分配采样已开启" />
          <Setting Id="DEV_ALLOCATIONS_OFF" String="内存分配采样已关闭" />
        </xsl:when>
        <xsl:when test="/Strings/@lang='Traditional Chinese'">
          <Setting Id="DEV_TRACE_HUD_GAPS" String="追蹤 HUD 更新間隔" Description="從下次 Debug 錄製開始，記錄 HUD 更新延遲。一般效能比較時請關閉此選項和記憶體配置取樣。" />
          <Setting Id="DEV_HUD_TRACE_OVERRIDE" String="環境變數強制啟用 HUD 追蹤" />
          <Setting Id="DEV_HUD_TRACE_ON" String="HUD 追蹤已開啟" />
          <Setting Id="DEV_HUD_TRACE_OFF" String="HUD 追蹤已關閉" />
          <Setting Id="DEV_ALLOCATIONS_ON" String="記憶體配置取樣已開啟" />
          <Setting Id="DEV_ALLOCATIONS_OFF" String="記憶體配置取樣已關閉" />
        </xsl:when>
        <xsl:when test="/Strings/@lang='German'">
          <Setting Id="DEV_TRACE_HUD_GAPS" String="HUD-Verzögerungen erfassen" Description="Erfasst ab der nächsten Debug-Aufzeichnung Verzögerungen im HUD. Für normale Vergleiche diese Option und die Speicheranalyse deaktivieren." />
          <Setting Id="DEV_HUD_TRACE_OVERRIDE" String="HUD-Erfassung per Umgebungsvariable aktiviert" />
          <Setting Id="DEV_HUD_TRACE_ON" String="HUD-Erfassung aktiv" />
          <Setting Id="DEV_HUD_TRACE_OFF" String="HUD-Erfassung aus" />
          <Setting Id="DEV_ALLOCATIONS_ON" String="Speicheranalyse aktiv" />
          <Setting Id="DEV_ALLOCATIONS_OFF" String="Speicheranalyse aus" />
        </xsl:when>
        <xsl:when test="/Strings/@lang='Spanish' or /Strings/@lang='Latin American Spanish'">
          <Setting Id="DEV_TRACE_HUD_GAPS" String="Registrar pausas del HUD" Description="Registra retrasos del HUD a partir de la próxima grabación de Debug. Para comparaciones normales, desactiva esta opción y el muestreo de asignaciones." />
          <Setting Id="DEV_HUD_TRACE_OVERRIDE" String="Rastreo del HUD forzado por la variable de entorno" />
          <Setting Id="DEV_HUD_TRACE_ON" String="Rastreo del HUD activo" />
          <Setting Id="DEV_HUD_TRACE_OFF" String="Rastreo del HUD inactivo" />
          <Setting Id="DEV_ALLOCATIONS_ON" String="Muestreo de asignaciones activo" />
          <Setting Id="DEV_ALLOCATIONS_OFF" String="Muestreo de asignaciones inactivo" />
        </xsl:when>
        <xsl:when test="/Strings/@lang='French'">
          <Setting Id="DEV_TRACE_HUD_GAPS" String="Tracer les retards du HUD" Description="Trace les retards du HUD dès le prochain enregistrement Debug. Pour les comparaisons ordinaires, désactivez cette option et l’analyse des allocations." />
          <Setting Id="DEV_HUD_TRACE_OVERRIDE" String="Traçage du HUD imposé par la variable d’environnement" />
          <Setting Id="DEV_HUD_TRACE_ON" String="Traçage du HUD actif" />
          <Setting Id="DEV_HUD_TRACE_OFF" String="Traçage du HUD inactif" />
          <Setting Id="DEV_ALLOCATIONS_ON" String="Analyse des allocations active" />
          <Setting Id="DEV_ALLOCATIONS_OFF" String="Analyse des allocations inactive" />
        </xsl:when>
        <xsl:when test="/Strings/@lang='Italian'">
          <Setting Id="DEV_TRACE_HUD_GAPS" String="Registra i ritardi dell’HUD" Description="Registra i ritardi dell’HUD dalla prossima sessione Debug. Per i confronti ordinari disattiva questa opzione e il campionamento delle allocazioni." />
          <Setting Id="DEV_HUD_TRACE_OVERRIDE" String="Tracciamento HUD attivato dalla variabile di ambiente" />
          <Setting Id="DEV_HUD_TRACE_ON" String="Tracciamento HUD attivo" />
          <Setting Id="DEV_HUD_TRACE_OFF" String="Tracciamento HUD disattivato" />
          <Setting Id="DEV_ALLOCATIONS_ON" String="Campionamento allocazioni attivo" />
          <Setting Id="DEV_ALLOCATIONS_OFF" String="Campionamento allocazioni disattivato" />
        </xsl:when>
        <xsl:when test="/Strings/@lang='Japanese'">
          <Setting Id="DEV_TRACE_HUD_GAPS" String="HUD の更新間隔を追跡" Description="次回の Debug 記録から HUD の更新遅延を記録します。通常の性能比較ではこの設定とメモリ割り当てのサンプリングをオフにしてください。" />
          <Setting Id="DEV_HUD_TRACE_OVERRIDE" String="環境変数により HUD 追跡が有効です" />
          <Setting Id="DEV_HUD_TRACE_ON" String="HUD 追跡オン" />
          <Setting Id="DEV_HUD_TRACE_OFF" String="HUD 追跡オフ" />
          <Setting Id="DEV_ALLOCATIONS_ON" String="割り当てサンプリング有効" />
          <Setting Id="DEV_ALLOCATIONS_OFF" String="割り当てサンプリング無効" />
        </xsl:when>
        <xsl:when test="/Strings/@lang='Korean'">
          <Setting Id="DEV_TRACE_HUD_GAPS" String="HUD 갱신 간격 추적" Description="다음 Debug 기록부터 HUD 갱신 지연을 기록합니다. 일반 성능 비교 시 이 옵션과 메모리 할당 샘플링을 끄세요." />
          <Setting Id="DEV_HUD_TRACE_OVERRIDE" String="환경 변수로 HUD 추적 활성화됨" />
          <Setting Id="DEV_HUD_TRACE_ON" String="HUD 추적 켜짐" />
          <Setting Id="DEV_HUD_TRACE_OFF" String="HUD 추적 꺼짐" />
          <Setting Id="DEV_ALLOCATIONS_ON" String="할당 샘플링 켜짐" />
          <Setting Id="DEV_ALLOCATIONS_OFF" String="할당 샘플링 꺼짐" />
        </xsl:when>
        <xsl:when test="/Strings/@lang='Portuguese'">
          <Setting Id="DEV_TRACE_HUD_GAPS" String="Rastrear atrasos do HUD" Description="Registra atrasos do HUD a partir da próxima gravação de Debug. Para comparações comuns, desative esta opção e a amostragem de alocações." />
          <Setting Id="DEV_HUD_TRACE_OVERRIDE" String="Rastreamento do HUD ativado pela variável de ambiente" />
          <Setting Id="DEV_HUD_TRACE_ON" String="Rastreamento do HUD ativo" />
          <Setting Id="DEV_HUD_TRACE_OFF" String="Rastreamento do HUD inativo" />
          <Setting Id="DEV_ALLOCATIONS_ON" String="Amostragem de alocações ativa" />
          <Setting Id="DEV_ALLOCATIONS_OFF" String="Amostragem de alocações inativa" />
        </xsl:when>
        <xsl:when test="/Strings/@lang='Русский'">
          <Setting Id="DEV_TRACE_HUD_GAPS" String="Отслеживать задержки HUD" Description="Отслеживает задержки HUD со следующей записи Debug. Для обычных сравнений отключите эту настройку и анализ выделения памяти." />
          <Setting Id="DEV_HUD_TRACE_OVERRIDE" String="Трассировка HUD включена переменной среды" />
          <Setting Id="DEV_HUD_TRACE_ON" String="Трассировка HUD включена" />
          <Setting Id="DEV_HUD_TRACE_OFF" String="Трассировка HUD выключена" />
          <Setting Id="DEV_ALLOCATIONS_ON" String="Анализ памяти включён" />
          <Setting Id="DEV_ALLOCATIONS_OFF" String="Анализ памяти выключен" />
        </xsl:when>
        <xsl:otherwise>
          <Setting Id="DEV_TRACE_HUD_GAPS" String="Trace HUD update gaps" Description="Record HUD delays starting with the next Debug session. For ordinary comparisons, turn off this option and allocation sampling." />
          <Setting Id="DEV_HUD_TRACE_OVERRIDE" String="HUD tracing forced by environment" />
          <Setting Id="DEV_HUD_TRACE_ON" String="HUD tracing on" />
          <Setting Id="DEV_HUD_TRACE_OFF" String="HUD tracing off" />
          <Setting Id="DEV_ALLOCATIONS_ON" String="Allocation sampling on" />
          <Setting Id="DEV_ALLOCATIONS_OFF" String="Allocation sampling off" />
        </xsl:otherwise>
      </xsl:choose>
    </xsl:copy>
  </xsl:template>
</xsl:stylesheet>
