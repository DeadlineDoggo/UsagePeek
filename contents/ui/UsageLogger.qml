import QtQuick
import org.kde.ksysguard.sensors as Sensors
import "Tags.js" as Tags

// Non-visual: watches one sensor and writes to the system journal (via logger) while its usage is
// at or above the limit: at once on the first occurrence, then every `interval` seconds, and once
// more when it has dropped back. View with: journalctl -t usagepeek
Item {
    id: tl

    required property string sensorId
    required property string sensorName
    required property var cfg
    // run(command) is provided by the parent (shared executable data source)
    required property var run

    readonly property bool isBytes: Tags.isBytes(sensorId)
    readonly property real value: sensor.value === undefined || isNaN(Number(sensor.value)) ? NaN : Number(sensor.value)
    readonly property real totalValue: totalSensor.value === undefined || isNaN(Number(totalSensor.value)) ? NaN : Number(totalSensor.value)
    // Percent sensors give 0..100 directly; byte sensors are divided by the matching "total" sensor
    readonly property real percent: isNaN(value) ? NaN : isBytes ? (totalValue > 0 ? value / totalValue * 100 : NaN) : value
    property bool alerting: false
    property double lastLog: 0
    property real peak: 0
    readonly property real hysteresis: 2   // percentage points below the limit before the alert resets

    Sensors.Sensor {
        id: totalSensor
        sensorId: tl.isBytes ? Tags.totalId(tl.sensorId) : ""
        updateRateLimit: tl.cfg.updateRate * 1000
    }

    Sensors.Sensor {
        id: sensor
        sensorId: tl.sensorId
        updateRateLimit: tl.cfg.updateRate * 1000
    }

    function label() { return sensorName.length > 0 ? sensorName : sensorId; }

    function check() {
        const t = percent, limit = cfg.logThreshold, now = Date.now();
        if (isNaN(t)) return;
        if (t >= limit) {
            peak = Math.max(peak, t);
            if (!alerting || now - lastLog >= cfg.logInterval * 1000) {
                run("user.warning", "%1 (%2) at %3%, over the %4% limit".arg(label()).arg(sensorId).arg(t.toFixed(1)).arg(limit));
                alerting = true;
                lastLog = now;
            }
        } else if (alerting && t < limit - hysteresis) {
            run("user.notice", "%1 (%2) back to %3% (peak %4%)".arg(label()).arg(sensorId).arg(t.toFixed(1)).arg(peak.toFixed(1)));
            alerting = false;
            peak = 0;
        }
    }

    // Checked on a timer too: the periodic repeat must fire even if the value stays constant
    Timer {
        interval: Math.max(1, tl.cfg.updateRate) * 1000
        running: true; repeat: true; triggeredOnStart: true
        onTriggered: tl.check()
    }
}
