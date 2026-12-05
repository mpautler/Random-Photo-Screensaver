using System;
using System.Runtime.InteropServices;

namespace RPS {
    /// <summary>
    /// COM-visible host object for Monitor WebView2 JavaScript interop.
    /// Wraps Monitor methods to avoid marking the entire Form as COM visible.
    /// JavaScript calls this object synchronously (see WebView2Helper.BuildExternalShimScript), so the calling
    /// page is blocked until a method returns: methods that update the page are deferred with BeginInvoke.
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
        /// Rotate image (called from JavaScript); updates the page, so deferred.
        /// </summary>
        public void rotateImage(int degrees) {
            _monitor.BeginInvoke(new Action(() => _monitor.rotateImage(degrees)));
        }

        /// <summary>
        /// Save debug information (called from JavaScript); reads the page, so deferred.
        /// </summary>
        public string saveDebug() {
            _monitor.BeginInvoke(new Action(() => _monitor.saveDebug()));
            return null;
        }

        /// <summary>
        /// Video duration reported by monitor.js, used to keep the slide up until a video has finished.
        /// </summary>
        public void jsOverrideTimerInterval(double duration) {
            _monitor.BeginInvoke(new Action(() => _monitor.jsOverrideTimerInterval((float)duration)));
        }

        /// <summary>
        /// The page couldn't decode the shown media; the monitor skips to the next item (updates the page, so deferred).
        /// </summary>
        public void jsMediaFailed(string source) {
            _monitor.BeginInvoke(new Action(() => _monitor.jsMediaFailed(source)));
        }
    }
}
