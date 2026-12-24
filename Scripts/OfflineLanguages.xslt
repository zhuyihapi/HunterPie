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
</xsl:stylesheet>
