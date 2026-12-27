using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Items
{
    /// <summary>
    /// Valor de uma sucata que o mod cria no meio da rodada (recompensas do Bowser, Isaac/pinguim de teste).
    /// Não usa RoundManager.SyncScrapValuesClientRpc: aquele é o sorteio da lua inteira e SUBSTITUI o total
    /// da lua pelos itens passados (e zera o coletado), então o relatório do fim do dia mostrava "41 de 41"
    /// como se só existisse o item do mod. Aqui o valor é somado ao total, como a colmeia e a arma do
    /// Nutcracker fazem no jogo.
    /// </summary>
    internal static class ScrapValue
    {
        public static void Register()
        {
            Net.On("ScrapValue", (s, r) => OnValue(r));
        }

        /// <summary>Host, logo depois do Spawn().</summary>
        public static void HostSet(NetworkObject net, int value)
        {
            ulong id = net.NetworkObjectId;
            Net.ToAll("ScrapValue", w =>
            {
                w.WriteValueSafe(id);
                w.WriteValueSafe(value);
            });
        }

        private static void OnValue(FastBufferReader r)
        {
            r.ReadValueSafe(out ulong id);
            r.ReadValueSafe(out int value);
            if (!Apply(id, value) && StartOfRound.Instance != null)
            {
                // a mensagem pode chegar antes do objeto existir no cliente
                StartOfRound.Instance.StartCoroutine(Retry(id, value));
            }
        }

        private static IEnumerator Retry(ulong id, int value)
        {
            for (float t = 0f; t < 3f; t += Time.deltaTime)
            {
                yield return null;
                if (Apply(id, value))
                {
                    yield break;
                }
            }
            Plugin.Log.LogWarning($"Scrap value {value} for object {id} arrived but the object never showed up.");
        }

        private static bool Apply(ulong id, int value)
        {
            if (Net.Manager == null || !Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) || obj == null)
            {
                return false;
            }
            var item = obj.GetComponentInChildren<GrabbableObject>();
            if (item == null)
            {
                return true;
            }
            item.SetScrapValue(value);
            if (!Net.IsHost && !item.isHeld && item.transform.position.y > -80f)
            {
                // every item starts out as "inside"; only the host knew better (lightning warnings and spray paint look at this)
                item.isInFactory = false;
            }
            if (RoundManager.Instance != null)
            {
                RoundManager.Instance.totalScrapValueInLevel += value;
            }
            return true;
        }
    }
}
