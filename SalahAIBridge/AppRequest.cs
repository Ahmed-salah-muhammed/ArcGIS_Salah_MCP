using System;
using System.Collections.Generic;

namespace SalahAIBridge
{
    /// <summary>
    /// What the user last did from the ribbon, for the assistant to pick up: MCP is client→server, so the
    /// add-in cannot call the agent; it parks a note here and the agent reads it with the
    /// <c>get_request</c> bridge command (<c>live_get_request</c>). Every ribbon action that produces
    /// something writes one: Publish (the items and their ids), Create Web App / Create Dashboard (the
    /// folder and the preview address) and Deploy Web App (the repository and the live address) — so
    /// "deploy what I just published" works without the user copying ids by hand.
    /// In-process only; not persisted. One immutable note, swapped under a lock: it is written from the UI
    /// thread and read from the listener's worker threads.
    /// </summary>
    internal static class AppRequest
    {
        private sealed record Note(string Kind, string Text, DateTime CreatedAt);

        private static readonly object Gate = new();
        private static Note _note;

        /// <param name="kind">publish | web_app | dashboard | deploy</param>
        /// <param name="text">a short JSON document describing the result</param>
        public static void Set(string kind, string text)
        {
            lock (Gate) _note = new Note(kind, text, DateTime.Now);
        }

        public static void Clear()
        {
            lock (Gate) _note = null;
        }

        /// <summary>The note as the reply of <c>get_request</c>; <paramref name="clear"/> consumes it atomically.</summary>
        public static Dictionary<string, object> Snapshot(bool clear = false)
        {
            Note note;
            lock (Gate)
            {
                note = _note;
                if (clear) _note = null;
            }
            return new Dictionary<string, object>
            {
                ["pending"] = note != null,
                ["kind"] = note?.Kind,
                ["text"] = note?.Text,
                ["created_at"] = note?.CreatedAt.ToString("o"),
            };
        }
    }
}
