import QtQuick
import QtQuick.Controls as QQC2
import QtQuick.Layouts
import org.kde.kirigami as Kirigami
import org.kde.kcmutils as KCM

// Opt-in logging of high usage to the system journal
KCM.SimpleKCM {
    id: page
    property bool cfg_logEnabled
    property int  cfg_logThreshold
    property int  cfg_logInterval

    Kirigami.FormLayout {
        Kirigami.InlineMessage {
            Kirigami.FormData.isSection: true
            Layout.fillWidth: true
            visible: true
            text: i18n("When enabled, every selected sensor at or above the limit is written to the system journal: immediately on the first occurrence, then repeatedly at the chosen interval, and once when it drops back. Read it with: journalctl -t usagepeek")
        }
        QQC2.CheckBox { text: i18n("Log high usage to the system journal"); checked: page.cfg_logEnabled
                        onToggled: page.cfg_logEnabled = checked }
        QQC2.SpinBox { Kirigami.FormData.label: i18n("Log at or above (%):"); from: 50; to: 100; value: page.cfg_logThreshold
                       enabled: page.cfg_logEnabled; onValueModified: page.cfg_logThreshold = value }
        QQC2.SpinBox { Kirigami.FormData.label: i18n("Repeat while high, every (s):"); from: 5; to: 3600; stepSize: 5; value: page.cfg_logInterval
                       enabled: page.cfg_logEnabled; onValueModified: page.cfg_logInterval = value }
        QQC2.Label {
            Layout.maximumWidth: Kirigami.Units.gridUnit * 20
            wrapMode: Text.WordWrap
            font: Kirigami.Theme.smallFont
            text: i18n("The limit is a percentage of capacity. Entries use tag usagepeek (warning when high, notice when back to normal). Needs the logger tool (util-linux). Logging only runs while the widget is loaded.")
        }
    }
}
