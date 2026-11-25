using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace UTTT {

    /// <summary>
    /// Per-tab storage and clipboard. In the browser this is sessionStorage (one value per tab,
    /// kept across reloads); in the Editor and desktop builds it falls back to memory, so each
    /// process (or Multiplayer Play Mode clone) is its own player.
    /// </summary>
    public static class BrowserBridge {

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern string UTTT_SessionGet(string key);
        [DllImport("__Internal")] private static extern void UTTT_SessionSet(string key, string value);
        [DllImport("__Internal")] private static extern void UTTT_SessionRemove(string key);
        [DllImport("__Internal")] private static extern int UTTT_CopyText(string text);
#else
        private static readonly System.Collections.Generic.Dictionary<string, string> memory =
            new System.Collections.Generic.Dictionary<string, string>();
        private static string UTTT_SessionGet(string key) => memory.TryGetValue(key, out string v) ? v : null;
        private static void UTTT_SessionSet(string key, string value) => memory[key] = value;
        private static void UTTT_SessionRemove(string key) => memory.Remove(key);
        private static int UTTT_CopyText(string text) {
            GUIUtility.systemCopyBuffer = text;
            return 1;
        }
#endif

        public static string Get(string key) => UTTT_SessionGet(key);
        public static void Set(string key, string value) => UTTT_SessionSet(key, value);
        public static void Remove(string key) => UTTT_SessionRemove(key);
        public static bool Copy(string text) => UTTT_CopyText(text) == 1;

        /// <summary>A stable id for this tab, used as the Authentication profile.</summary>
        public static string TabId {
            get {
                // iframes on one page share sessionStorage, so ?p=NAME separates them (used by side-by-side.html).
                string key = "uttt.tab" + UrlParam("p");
                string id = Get(key);
                if (string.IsNullOrEmpty(id)) {
                    id = "t" + Guid.NewGuid().ToString("N").Substring(0, 12);
                    Set(key, id);
                }
                return id;
            }
        }

        /// <summary>Reads ?room=CODE from the page URL.</summary>
        public static string RoomFromUrl() {
            string code = UrlParam("room").Trim().ToUpperInvariant();
            return code.Length > 0 ? code : null;
        }

        /// <summary>Value of a query parameter in the page URL, or "".</summary>
        public static string UrlParam(string name) {
            string url = Application.absoluteURL;
            if (string.IsNullOrEmpty(url)) return "";
            int q = url.IndexOf('?');
            if (q < 0) return "";
            string prefix = name + "=";
            foreach (string pair in url.Substring(q + 1).Split('&', '#')) {
                if (pair.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
                    string value = Uri.UnescapeDataString(pair.Substring(prefix.Length));
                    // Keep it safe for an Authentication profile name.
                    var clean = new System.Text.StringBuilder();
                    foreach (char ch in value) {
                        if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_') clean.Append(ch);
                    }
                    return clean.Length > 12 ? clean.ToString(0, 12) : clean.ToString();
                }
            }
            return "";
        }

        /// <summary>The page URL with ?room=CODE, for sharing.</summary>
        public static string InviteLink(string code) {
            string url = Application.absoluteURL;
            if (string.IsNullOrEmpty(url) || !url.StartsWith("http")) return null;
            int cut = url.IndexOfAny(new[] { '?', '#' });
            if (cut >= 0) url = url.Substring(0, cut);
            return url + "?room=" + code;
        }
    }
}
