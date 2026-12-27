using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;

namespace BowserMod
{
    /// <summary>
    /// Mensagens nomeadas do Netcode (CustomMessagingManager). Não precisam de NetworkObject
    /// nem de patch de RPC. O host é a autoridade: clientes pedem, o host decide e repassa.
    /// </summary>
    internal static class Net
    {
        public delegate void Handler(ulong sender, FastBufferReader reader);

        private const string Prefix = "BowserMod.";
        private const int MaxSize = 1024;

        private static readonly Dictionary<string, Handler> handlers = new Dictionary<string, Handler>();
        private static readonly HashSet<string> notHostWarned = new HashSet<string>();
        private static CustomMessagingManager registeredOn;

        public static NetworkManager Manager => NetworkManager.Singleton;

        public static bool IsHost => Manager != null && Manager.IsServer;

        public static bool Active => Manager != null && Manager.IsListening && Manager.CustomMessagingManager != null;

        public static ulong LocalId => Manager.LocalClientId;

        public static void On(string name, Handler handler)
        {
            handlers[name] = handler;
            if (registeredOn != null && Active && registeredOn == Manager.CustomMessagingManager)
            {
                Manager.CustomMessagingManager.RegisterNamedMessageHandler(Prefix + name, (s, r) => Dispatch(name, s, r));
            }
        }

        /// <summary>Registra todos os handlers no NetworkManager atual (chamar quando a partida começa).</summary>
        public static void RegisterAll()
        {
            if (!Active || registeredOn == Manager.CustomMessagingManager)
            {
                return;
            }
            registeredOn = Manager.CustomMessagingManager;
            foreach (var name in handlers.Keys)
            {
                string n = name;
                Manager.CustomMessagingManager.RegisterNamedMessageHandler(Prefix + n, (s, r) => Dispatch(n, s, r));
            }
            Plugin.Log.LogInfo($"Network: {handlers.Count} messages registered ({(IsHost ? "host" : "client")}).");
        }

        public static void UnregisterAll()
        {
            if (registeredOn != null)
            {
                foreach (var name in handlers.Keys)
                {
                    registeredOn.UnregisterNamedMessageHandler(Prefix + name);
                }
            }
            registeredOn = null;
        }

        private static void Dispatch(string name, ulong sender, FastBufferReader reader)
        {
            try
            {
                handlers[name](sender, reader);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Error handling message {name} from {sender}: {e}");
            }
        }

        /// <summary>Cliente -> host. No próprio host, executa direto.</summary>
        public static void ToHost(string name, Action<FastBufferWriter> write, NetworkDelivery delivery = NetworkDelivery.Reliable)
        {
            if (!Active)
            {
                return;
            }
            using (var w = new FastBufferWriter(64, Allocator.Temp, MaxSize))
            {
                write(w);
                if (IsHost)
                {
                    RunLocal(name, LocalId, w);
                }
                else
                {
                    Manager.CustomMessagingManager.SendNamedMessage(Prefix + name, NetworkManager.ServerClientId, w, delivery);
                }
            }
        }

        /// <summary>Só o host distribui: chamado num cliente, nada chega a ninguém (um erro difícil de ver jogando sozinho).</summary>
        private static void WarnNotHost(string name)
        {
            if (Active && !IsHost && notHostWarned.Add(name))
            {
                Plugin.Log.LogWarning($"Network: {name} was sent by a client and went nowhere (only the host can send it to everyone).");
            }
        }

        /// <summary>Host -> um cliente só (no próprio host, executa direto).</summary>
        public static void ToClient(string name, ulong client, Action<FastBufferWriter> write, NetworkDelivery delivery = NetworkDelivery.Reliable)
        {
            if (!Active || !IsHost)
            {
                WarnNotHost(name);
                return;
            }
            using (var w = new FastBufferWriter(64, Allocator.Temp, MaxSize))
            {
                write(w);
                if (client == LocalId)
                {
                    RunLocal(name, LocalId, w);
                }
                else
                {
                    Manager.CustomMessagingManager.SendNamedMessage(Prefix + name, client, w, delivery);
                }
            }
        }

        /// <summary>Host -> todos (inclusive o próprio host, executado localmente).</summary>
        public static void ToAll(string name, Action<FastBufferWriter> write, NetworkDelivery delivery = NetworkDelivery.Reliable, ulong except = ulong.MaxValue)
        {
            if (!Active || !IsHost)
            {
                WarnNotHost(name);
                return;
            }
            using (var w = new FastBufferWriter(64, Allocator.Temp, MaxSize))
            {
                write(w);
                foreach (var id in Manager.ConnectedClientsIds)
                {
                    if (id == LocalId || id == except)
                    {
                        continue;
                    }
                    Manager.CustomMessagingManager.SendNamedMessage(Prefix + name, id, w, delivery);
                }
                if (except != LocalId)
                {
                    RunLocal(name, LocalId, w);
                }
            }
        }

        /// <summary>
        /// Host: o jogador de índice <paramref name="index"/> é mesmo de quem mandou a mensagem? (mensagens de
        /// cliente trazem o índice do próprio jogador; sem esta checagem um cliente poderia agir por outro).
        /// </summary>
        public static bool Owns(ulong sender, int index)
        {
            var all = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            if (all == null || index < 0 || index >= all.Length || all[index] == null)
            {
                return false;
            }
            if (all[index].actualClientId == sender)
            {
                return true;
            }
            Plugin.Log.LogWarning($"Network: message from client {sender} claimed to be player {index}; ignored.");
            return false;
        }

        private static void RunLocal(string name, ulong sender, FastBufferWriter w)
        {
            using (var r = new FastBufferReader(w, Allocator.Temp))
            {
                Dispatch(name, sender, r);
            }
        }
    }
}
