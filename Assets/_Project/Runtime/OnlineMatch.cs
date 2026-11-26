using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UTTT.Core;

namespace UTTT {

    /// <summary>
    /// Online game over Netcode for GameObjects.
    ///
    /// The host owns a <see cref="MatchSession"/> and is the only place where rules run. Clients
    /// send intents ("play cell 40", "rematch") as named messages and draw whatever snapshot the
    /// host sends back. The host maps each connection to a seat through connection approval, using
    /// the Authentication player id, so a client cannot pick its mark or act for the other seat.
    ///
    /// Reconnect: when a guest drops, the host keeps the seat for 30 s (see MatchSession) while the
    /// guest retries the same Relay code. The returning connection is approved into the same seat
    /// and receives the full snapshot.
    /// </summary>
    public sealed class OnlineMatch : MatchController {

        private const string MsgMove = "uttt.move";
        private const string MsgRematch = "uttt.rematch";
        private const string MsgSnapshot = "uttt.snapshot";
        private const string MsgClosing = "uttt.closing";
        private const string MsgLeaving = "uttt.leaving";
        private const string PayloadPrefix = "uttt1|";
        private static string StoredCodeKey => "uttt.room" + BrowserBridge.UrlParam("p");
        private static string StoredAtKey => "uttt.room.at" + BrowserBridge.UrlParam("p");
        private const float RetryInterval = 2.5f;

        private readonly MonoBehaviour runner;
        private readonly bool isHost;
        private string code;
        private readonly UltimateBoard clientBoard = new UltimateBoard();

        // Host only.
        private MatchSession session;
        private readonly Dictionary<ulong, int> clientSeats = new Dictionary<ulong, int>();
        private readonly List<ulong> staleClients = new List<ulong>();
        private double now;
        private double nextCountdownBroadcast;
        private double nextRemember;

        // Client only.
        private bool leaving;
        private bool reconnecting;
        private bool hasSnapshot;
        private Coroutine reconnectRoutine;

        private NetworkManager Net => NetworkManager.Singleton;

        public override UltimateBoard Board => isHost ? session.Board : clientBoard;
        public override string OpponentLabel => isHost ? "Guest" : "Host";
        public override string RoomCode => code;

        private OnlineMatch(MonoBehaviour runner, bool isHost, string code) {
            this.runner = runner;
            this.isHost = isHost;
            this.code = code;
            LocalSeat = isHost ? 0 : 1;
        }

        // ---------- Creation ----------

        public static async System.Threading.Tasks.Task<OnlineMatch> HostAsync(MonoBehaviour runner) {
            await OnlineServices.EnsureSignedInAsync();
            OnlineServices.GetOrCreateNetworkManager();
            var match = new OnlineMatch(runner, true, null);
            match.session = new MatchSession();
            match.session.Changed += match.BroadcastSnapshot;
            // Approval must be in place before StartHost: the host approves its own connection too.
            match.Hook();
            try {
                match.code = await OnlineServices.StartHostAsync(Payload());
            } catch {
                match.Unhook();
                if (NetworkManager.Singleton.IsListening) NetworkManager.Singleton.Shutdown();
                throw;
            }
            match.RegisterHandlers();
            match.Snapshot = match.session.ToSnapshot(0);
            return match;
        }

        public static async System.Threading.Tasks.Task<OnlineMatch> JoinAsync(MonoBehaviour runner, string roomCode) {
            roomCode = roomCode.Trim().ToUpperInvariant();
            // Sign in before building the payload: it carries the player id.
            await OnlineServices.EnsureSignedInAsync();
            var match = new OnlineMatch(runner, false, roomCode);
            OnlineServices.GetOrCreateNetworkManager();
            match.Hook();
            try {
                await OnlineServices.StartClientAsync(roomCode, Payload());
            } catch {
                match.Unhook();
                throw;
            }
            match.RegisterHandlers();
            match.Remember();
            return match;
        }

        /// <summary>A room this tab was in less than 30 s ago (e.g. before a reload), or null.</summary>
        public static string RecentRoom() {
            string room = BrowserBridge.Get(StoredCodeKey);
            string at = BrowserBridge.Get(StoredAtKey);
            if (string.IsNullOrEmpty(room) || !long.TryParse(at, out long ticks)) return null;
            double age = (DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc)).TotalSeconds;
            return age >= 0 && age < MatchSession.ReconnectWindowSeconds ? room : null;
        }

        private void Remember() {
            if (isHost) return;
            BrowserBridge.Set(StoredCodeKey, code);
            BrowserBridge.Set(StoredAtKey, DateTime.UtcNow.Ticks.ToString());
        }

        private static void Forget() {
            BrowserBridge.Remove(StoredCodeKey);
            BrowserBridge.Remove(StoredAtKey);
        }

        private static byte[] Payload() => Encoding.UTF8.GetBytes(PayloadPrefix + OnlineServices.PlayerId);

        private void Hook() {
            NetworkManager net = Net;
            if (isHost) net.ConnectionApprovalCallback = ApproveConnection;
            net.OnClientConnectedCallback += OnClientConnected;
            net.OnClientDisconnectCallback += OnClientDisconnected;
            net.OnTransportFailure += OnTransportFailure;
        }

        private void Unhook() {
            NetworkManager net = Net;
            if (net == null) return;
            if (isHost) net.ConnectionApprovalCallback = null;
            net.OnClientConnectedCallback -= OnClientConnected;
            net.OnClientDisconnectCallback -= OnClientDisconnected;
            net.OnTransportFailure -= OnTransportFailure;
        }

        private void RegisterHandlers() {
            CustomMessagingManager messaging = Net.CustomMessagingManager;
            if (isHost) {
                messaging.RegisterNamedMessageHandler(MsgMove, OnMoveMessage);
                messaging.RegisterNamedMessageHandler(MsgRematch, OnRematchMessage);
                messaging.RegisterNamedMessageHandler(MsgLeaving, OnLeavingMessage);
            } else {
                messaging.RegisterNamedMessageHandler(MsgSnapshot, OnSnapshotMessage);
                messaging.RegisterNamedMessageHandler(MsgClosing, OnClosingMessage);
            }
        }

        private void UnregisterHandlers() {
            CustomMessagingManager messaging = Net?.CustomMessagingManager;
            if (messaging == null) return;
            foreach (string name in new[] { MsgMove, MsgRematch, MsgLeaving, MsgSnapshot, MsgClosing }) {
                messaging.UnregisterNamedMessageHandler(name);
            }
        }

        // ---------- Host: seats ----------

        private void ApproveConnection(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response) {
            response.CreatePlayerObject = false;
            string payload = request.Payload == null ? "" : Encoding.UTF8.GetString(request.Payload);
            if (!payload.StartsWith(PayloadPrefix)) {
                response.Approved = false;
                response.Reason = "Different game version. Reload the page.";
                return;
            }

            string playerId = payload.Substring(PayloadPrefix.Length);
            JoinResult result = session.Join(playerId, out int seat);
            if (result == JoinResult.RoomFull || result == JoinResult.InvalidPlayer) {
                response.Approved = false;
                response.Reason = result == JoinResult.RoomFull ? "This room already has two players." : "Sign-in failed.";
                return;
            }

            // The same player came back before the old connection timed out: drop the ghost.
            foreach (KeyValuePair<ulong, int> pair in clientSeats) {
                if (pair.Value == seat) staleClients.Add(pair.Key);
            }
            foreach (ulong stale in staleClients) clientSeats.Remove(stale);

            clientSeats[request.ClientNetworkId] = seat;
            response.Approved = true;
        }

        private void OnClientConnected(ulong clientId) {
            if (isHost) {
                if (clientId != Net.LocalClientId) SendSnapshot(clientId);
                foreach (ulong stale in staleClients) {
                    if (Net.ConnectedClients.ContainsKey(stale)) Net.DisconnectClient(stale);
                }
                staleClients.Clear();
            } else if (clientId == Net.LocalClientId) {
                reconnecting = false;
                ConnectionNote = null;
                Remember();
                RaiseUpdated();
            }
        }

        private void OnClientDisconnected(ulong clientId) {
            if (isHost) {
                if (clientId == Net.LocalClientId) return;
                if (clientSeats.TryGetValue(clientId, out int seat)) {
                    clientSeats.Remove(clientId);
                    session.Disconnect(seat, now);
                }
                return;
            }

            // Client: our own connection ended.
            if (leaving) return;
            // Our own approval reasons are plain sentences; transport-level ones look like "[Disconnect Event]...".
            string reason = Net.DisconnectReason;
            bool generic = string.IsNullOrEmpty(reason) || reason.StartsWith("[");
            if (!generic) {
                Close(reason);
            } else if (!hasSnapshot) {
                Close("Could not join. The room is full or no longer exists.");
            } else {
                BeginReconnect();
            }
        }

        private void OnTransportFailure() {
            if (isHost) Close("Lost the connection to Relay. The room is closed.");
            else if (!leaving) BeginReconnect();
        }

        // ---------- Host: messages ----------

        private void OnMoveMessage(ulong sender, FastBufferReader reader) {
            reader.ReadValueSafe(out int index);
            if (!clientSeats.TryGetValue(sender, out int seat)) return;
            MoveError error = session.RequestMove(seat, index);
            // A rejected move changes nothing, so resend the truth to that client only.
            if (error != MoveError.None) SendSnapshot(sender);
        }

        private void OnRematchMessage(ulong sender, FastBufferReader reader) {
            if (clientSeats.TryGetValue(sender, out int seat)) session.RequestRematch(seat);
        }

        private void OnLeavingMessage(ulong sender, FastBufferReader reader) {
            if (!clientSeats.TryGetValue(sender, out int seat)) return;
            clientSeats.Remove(sender);
            session.Leave(seat, now);
        }

        private void BroadcastSnapshot() {
            Snapshot = session.ToSnapshot(now);
            if (Net != null && Net.IsListening) {
                foreach (ulong clientId in clientSeats.Keys) {
                    if (clientId != Net.LocalClientId) SendSnapshot(clientId);
                }
            }
            RaiseUpdated();
        }

        private void SendSnapshot(ulong clientId) {
            byte[] bytes = session.WriteSnapshot(now);
            using var writer = new FastBufferWriter(bytes.Length + 8, Allocator.Temp);
            writer.WriteValueSafe(bytes);
            Net.CustomMessagingManager.SendNamedMessage(MsgSnapshot, clientId, writer, NetworkDelivery.ReliableSequenced);
        }

        // ---------- Client: messages ----------

        private void OnSnapshotMessage(ulong sender, FastBufferReader reader) {
            reader.ReadValueSafe(out byte[] bytes);
            try {
                Snapshot = MatchSnapshot.Deserialize(bytes, clientBoard);
                hasSnapshot = true;
            } catch (FormatException e) {
                Debug.LogWarning("Ignored a bad snapshot: " + e.Message);
                return;
            }
            RaiseUpdated();
        }

        private void OnClosingMessage(ulong sender, FastBufferReader reader) {
            leaving = true;
            Forget();
            Close("The host closed the room.");
        }

        private void SendToHost(string message, int value) {
            if (Net == null || !Net.IsConnectedClient) return;
            using var writer = new FastBufferWriter(8, Allocator.Temp);
            writer.WriteValueSafe(value);
            Net.CustomMessagingManager.SendNamedMessage(message, NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
        }

        // ---------- Client: reconnect ----------

        private void BeginReconnect() {
            if (reconnecting) return;
            reconnecting = true;
            reconnectRoutine = runner.StartCoroutine(ReconnectLoop());
        }

        private IEnumerator ReconnectLoop() {
            float started = Time.realtimeSinceStartup;
            int attempt = 0;
            while (!leaving && Time.realtimeSinceStartup - started < MatchSession.ReconnectWindowSeconds) {
                attempt++;
                int left = Mathf.CeilToInt(MatchSession.ReconnectWindowSeconds - (Time.realtimeSinceStartup - started));
                ConnectionNote = $"Connection lost. Reconnecting (try {attempt}, {left}s left)...";
                RaiseUpdated();

                // Wait for the old session to finish shutting down before starting a new one.
                if (Net.ShutdownInProgress) yield return new WaitUntil(() => !Net.ShutdownInProgress);
                if (Net.IsListening) Net.Shutdown();
                yield return new WaitUntil(() => !Net.ShutdownInProgress);

                var task = OnlineServices.StartClientAsync(code, Payload());
                yield return new WaitUntil(() => task.IsCompleted);
                if (!task.IsFaulted) {
                    RegisterHandlers();
                    float waitUntil = Time.realtimeSinceStartup + 6f;
                    yield return new WaitUntil(() => Net.IsConnectedClient || !Net.IsListening || Time.realtimeSinceStartup > waitUntil);
                    if (Net.IsConnectedClient) yield break;
                } else {
                    Debug.Log("Rejoin failed: " + task.Exception?.GetBaseException().Message);
                }
                yield return new WaitForSecondsRealtime(RetryInterval);
            }
            if (!leaving) Close("Could not reconnect within 30 seconds.");
        }

        // ---------- Commands from the UI ----------

        public override void Tick(double time) {
            now = time;
            if (!isHost) {
                // Keep "I was in this room just now" fresh, so a reload rejoins automatically.
                if (!leaving && Net != null && Net.IsConnectedClient && now >= nextRemember) {
                    nextRemember = now + 2;
                    Remember();
                }
                return;
            }
            session.Tick(now);
            // Keep the guest's countdown moving while a seat is held.
            if (session.DisconnectedSeat >= 0 && now >= nextCountdownBroadcast) {
                nextCountdownBroadcast = now + 1;
                BroadcastSnapshot();
            }
        }

        public override void PlayCell(int index) {
            if (isHost) session.RequestMove(LocalSeat, index);
            else SendToHost(MsgMove, index);
        }

        public override void RequestRematch() {
            if (isHost) session.RequestRematch(LocalSeat);
            else SendToHost(MsgRematch, 0);
        }

        public override void Leave() {
            leaving = true;
            Forget();
            if (isHost && Net != null && Net.IsListening) {
                foreach (ulong clientId in clientSeats.Keys) {
                    if (clientId == Net.LocalClientId) continue;
                    using var writer = new FastBufferWriter(4, Allocator.Temp);
                    Net.CustomMessagingManager.SendNamedMessage(MsgClosing, clientId, writer, NetworkDelivery.Reliable);
                }
                // Give the goodbye a frame to leave before the transport closes.
                runner.StartCoroutine(ShutdownNextFrame());
            } else if (!isHost && Net != null && Net.IsConnectedClient) {
                SendToHost(MsgLeaving, 0);
                runner.StartCoroutine(ShutdownNextFrame());
            } else {
                Shutdown();
            }
            RaiseEnded(null);
        }

        private IEnumerator ShutdownNextFrame() {
            yield return null;
            yield return null;
            Shutdown();
        }

        private void Close(string message) {
            leaving = true;
            Shutdown();
            RaiseEnded(message);
        }

        private void Shutdown() {
            if (reconnectRoutine != null) runner.StopCoroutine(reconnectRoutine);
            UnregisterHandlers();
            Unhook();
            if (Net != null && Net.IsListening) Net.Shutdown();
        }

        public override void Dispose() {
            if (!leaving) {
                leaving = true;
                Shutdown();
            }
        }
    }
}
