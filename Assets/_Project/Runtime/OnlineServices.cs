using System;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

namespace UTTT {

    /// <summary>
    /// Unity Gaming Services and Netcode setup: anonymous sign-in, Relay allocations over secure
    /// WebSockets (the only transport a browser can use) and a NetworkManager built in code.
    /// </summary>
    public static class OnlineServices {

        /// <summary>Relay protocol shared by every peer. Browsers can only speak WebSockets.</summary>
        private const string RelayProtocol = "wss";
        /// <summary>
        /// One guest seat plus one spare Relay slot: a returning guest can connect while Relay still
        /// holds its old connection, and a third visitor reaches connection approval, which refuses
        /// them with a readable reason instead of a transport error.
        /// </summary>
        private const int MaxGuests = 2;

        private static Task signInTask;

        public static string PlayerId => AuthenticationService.Instance.PlayerId;

        /// <summary>
        /// Initializes services and signs in anonymously once per tab. Each tab uses its own
        /// Authentication profile, so two tabs in the same browser are two different players,
        /// while a reload keeps the same player id (that is what lets a reload rejoin the seat).
        /// </summary>
        public static Task EnsureSignedInAsync() {
            if (signInTask == null || signInTask.IsFaulted || signInTask.IsCanceled) signInTask = SignInAsync();
            return signInTask;
        }

        private static async Task SignInAsync() {
            if (UnityServices.State != ServicesInitializationState.Initialized) {
                var options = new InitializationOptions().SetProfile(BrowserBridge.TabId);
                await UnityServices.InitializeAsync(options);
            }
            if (!AuthenticationService.Instance.IsSignedIn) {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }
        }

        public static NetworkManager GetOrCreateNetworkManager() {
            if (NetworkManager.Singleton != null) return NetworkManager.Singleton;

            var go = new GameObject("NetworkManager");
            UnityEngine.Object.DontDestroyOnLoad(go);
            var transport = go.AddComponent<UnityTransport>();
            transport.UseWebSockets = true;
            // Notice a dropped player in seconds instead of the 30 s default, so the
            // reconnect countdown on screen matches what actually happened.
            transport.DisconnectTimeoutMS = 8000;
            transport.HeartbeatTimeoutMS = 500;

            var manager = go.AddComponent<NetworkManager>();
            manager.NetworkConfig = new NetworkConfig {
                NetworkTransport = transport,
                ConnectionApproval = true,
                EnableSceneManagement = false,
                ClientConnectionBufferTimeout = 15,
            };
            return manager;
        }

        /// <summary>Creates a Relay allocation and returns its join code, which is the room code.</summary>
        public static async Task<string> StartHostAsync(byte[] connectionPayload) {
            await EnsureSignedInAsync();
            Allocation allocation = await RelayService.Instance.CreateAllocationAsync(MaxGuests);
            string code = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);

            NetworkManager manager = GetOrCreateNetworkManager();
            var transport = (UnityTransport)manager.NetworkConfig.NetworkTransport;
            transport.SetRelayServerData(allocation.ToRelayServerData(RelayProtocol));
            manager.NetworkConfig.ConnectionData = connectionPayload;
            if (!manager.StartHost()) throw new InvalidOperationException("Could not start the host.");
            return code;
        }

        public static async Task StartClientAsync(string code, byte[] connectionPayload) {
            await EnsureSignedInAsync();
            JoinAllocation allocation = await RelayService.Instance.JoinAllocationAsync(code);

            NetworkManager manager = GetOrCreateNetworkManager();
            var transport = (UnityTransport)manager.NetworkConfig.NetworkTransport;
            transport.SetRelayServerData(allocation.ToRelayServerData(RelayProtocol));
            manager.NetworkConfig.ConnectionData = connectionPayload;
            if (!manager.StartClient()) throw new InvalidOperationException("Could not start the client.");
        }

        public static string Describe(Exception e) {
            switch (e) {
                case RelayServiceException relay when relay.Reason == RelayExceptionReason.JoinCodeNotFound
                                                    || relay.Reason == RelayExceptionReason.InvalidRequest:
                    return "Room not found. Check the code.";
                case RelayServiceException relay:
                    return "Relay error: " + relay.Reason;
                case AuthenticationException:
                case RequestFailedException:
                    return "Could not reach Unity Gaming Services. Check your connection.";
                default:
                    return e.Message;
            }
        }
    }
}
