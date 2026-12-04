using System;
using System.Runtime.InteropServices;

namespace RPS {
    /// <summary>
    /// COM-visible host object for Monitor WebView2 JavaScript interop.
    /// Wraps Monitor methods to avoid marking the entire Form as COM visible.
    /// </summary>
    [ClassInterface(ClassInterfaceType.AutoDual)]
    [ComVisible(true)]
    public class MonitorHostObject {
        private readonly Monitor _monitor;

        public MonitorHostObject(Monitor monitor) {
            _monitor = monitor;
        }

        /// <summary>
        /// Check if running from RPS application (called from JavaScript)
        /// </summary>
        public bool RunningFromRPS() {
            return _monitor.RunningFromRPS();
        }

        /// <summary>
        /// Rotate image (called from JavaScript)
        /// </summary>
        public void rotateImage(int degrees) {
            _monitor.Invoke(new Action(() => _monitor.rotateImage(degrees)));
        }

        /// <summary>
        /// Save debug information (called from JavaScript)
        /// </summary>
        public string saveDebug() {
            return (string)_monitor.Invoke(new Func<string>(() => _monitor.saveDebug()));
        }
    }
}
