using System;
using System.Collections.Generic;
using System.Linq;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Company
{
    /// <summary>
    /// Props interativos das profundezas. Cada um vira um "estado" numerado na ordem de montagem (igual em todos os
    /// clientes, a planta é a mesma). Quem aperta [E] manda "DPropUp" ao host; o host decide o novo valor (ou recusa)
    /// e manda "DProp" (índice, valor, quem usou) para todos, que aplicam o efeito. Leituras (quadros, fitas) são só
    /// locais e não passam por aqui.
    /// </summary>
    internal partial class DepthsManager
    {
        private class PropState
        {
            public int Value, Start;
            /// <summary>Host: valor atual + quem usou → novo valor (null = recusa).</summary>
            public Func<int, ulong, int?> Decide;
            /// <summary>Todos: aplica o valor (ator = quem usou, live = acabou de acontecer).</summary>
            public Action<int, ulong> Apply;
            public InteractTrigger Trigger;
        }

        private readonly List<PropState> propStates = new List<PropState>();

        public static void RegisterInteract()
        {
            Net.On("DPropUp", (s, r) =>
            {
                r.ReadValueSafe(out int index);
                if (!Net.IsHost)
                {
                    return;
                }
                HostWhenBuilt(m => HostUse(m, s, index));
            });
            Net.On("DStateUp", (s, r) =>
            {
                // quem acabou de montar as profundezas (desceu depois) recebe o que os outros já mudaram
                if (Net.IsHost && Instance != null && Instance.Complete)
                {
                    Instance.SendStateTo(s);
                }
            });
            Net.On("DProp", (s, r) =>
            {
                r.ReadValueSafe(out int index);
                r.ReadValueSafe(out int value);
                r.ReadValueSafe(out ulong actor);
                Instance?.ApplyProp(index, value, actor);
            });
        }

        /// <summary>Pedidos que chegaram ao host antes de ele ter as profundezas montadas.</summary>
        private static readonly List<Action<DepthsManager>> pendingUps = new List<Action<DepthsManager>>();

        /// <summary>Host: atende agora; se ainda não desceu, monta as profundezas aqui também e atende quando terminar.</summary>
        private static void HostWhenBuilt(Action<DepthsManager> use)
        {
            if (Instance != null && Instance.Complete)
            {
                use(Instance);
                return;
            }
            EnsureStarted();
            pendingUps.Add(use);
        }

        /// <summary>Chamado no fim da montagem: o host atende os pedidos que esperavam, os outros pedem o estado de tudo.</summary>
        private void FlushPendingUps()
        {
            var waiting = pendingUps.ToArray();
            pendingUps.Clear();
            if (!Net.IsHost)
            {
                Net.ToHost("DStateUp", w => { });
                return;
            }
            foreach (var use in waiting)
            {
                use(this);
            }
        }

        /// <summary>Host: manda para um jogador tudo o que já não está como no começo (sem ator: nada de efeito em quem usou).</summary>
        private void SendStateTo(ulong client)
        {
            int n = 0;
            for (int i = 0; i < propStates.Count; i++)
            {
                if (propStates[i].Value == propStates[i].Start)
                {
                    continue;
                }
                int index = i, value = propStates[i].Value;
                Net.ToClient("DProp", client, w =>
                {
                    w.WriteValueSafe(index);
                    w.WriteValueSafe(value);
                    w.WriteValueSafe(ulong.MaxValue);
                });
                n++;
            }
            for (int i = 0; i < switchGroups.Count; i++)
            {
                if (!switchGroups[i].On)
                {
                    continue;
                }
                int index = i;
                Net.ToClient("DSwitch", client, w =>
                {
                    w.WriteValueSafe(index);
                    w.WriteValueSafe(true);
                });
                n++;
            }
            Plugin.Log.LogInfo($"Company depths: sent {n} changed props and lights to client {client}.");
        }

        /// <summary>Teste: valor de cada prop e luz, para comparar as cópias.</summary>
        public string DebugStates() => $"props {string.Join(",", propStates.Select(x => x.Value))} lights {string.Join("", switchGroups.Select(x => x.On ? 1 : 0))}";

        private static void HostUse(DepthsManager m, ulong s, int index)
        {
            {
                if (index < 0 || index >= m.propStates.Count)
                {
                    return;
                }
                var st = m.propStates[index];
                int? next = st.Decide(st.Value, s);
                if (next == null)
                {
                    return;
                }
                m.HostSet(index, next.Value, s);
            }
        }

        /// <summary>Host: muda o valor de um estado e manda para todos (inclusive ele mesmo).</summary>
        private void HostSet(int index, int value, ulong actor)
        {
            if (!Net.IsHost || index < 0 || index >= propStates.Count)
            {
                return;
            }
            propStates[index].Value = value;
            Net.ToAll("DProp", w =>
            {
                w.WriteValueSafe(index);
                w.WriteValueSafe(value);
                w.WriteValueSafe(actor);
            });
        }

        private void ApplyProp(int index, int value, ulong actor)
        {
            if (index < 0 || index >= propStates.Count)
            {
                return;
            }
            var st = propStates[index];
            st.Value = value;
            try
            {
                st.Apply(value, actor);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Company depths: prop {index} failed: {e}");
            }
        }

        /// <summary>Um estado sincronizado sem gatilho próprio (máquina de estados de uma armadilha): só o host muda, com <see cref="HostSet"/>.</summary>
        private int SyncedState(int start, Action<int, ulong> apply, Func<int, ulong, int?> decide = null)
        {
            int index = propStates.Count;
            propStates.Add(new PropState { Value = start, Start = start, Decide = decide ?? ((v, who) => null), Apply = apply });
            return index;
        }

        /// <summary>Para os comportamentos (MonoBehaviour) das armadilhas: host muda um estado.</summary>
        internal void HostSetState(int index, int value) => HostSet(index, value, 0UL);

        private int StateValue(int index) => index >= 0 && index < propStates.Count ? propStates[index].Value : 0;

        /// <summary>
        /// Registra um prop interativo com o gatilho [E] em <paramref name="local"/> (quadro da sala).
        /// <paramref name="tip"/> recebe o valor atual e devolve a dica da mira ("" = desligado).
        /// </summary>
        private int Interactive(FacilityKit k, string name, Vector3 local, Vector3 size, float hold, int start,
            Func<int, ulong, int?> decide, Action<int, ulong> apply, Func<int, string> tip)
        {
            int index = propStates.Count;
            var st = new PropState { Value = start, Start = start, Decide = decide };
            propStates.Add(st);
            var trigger = DrillFx.Trigger(k.Root, "Use" + name, local, size, hold, p => Net.ToHost("DPropUp", w => w.WriteValueSafe(index)));
            st.Trigger = trigger;
            void Refresh(int v)
            {
                string t = tip(v);
                trigger.interactable = !string.IsNullOrEmpty(t);
                trigger.hoverTip = t ?? "";
                trigger.disabledHoverTip = "";
            }
            st.Apply = (v, actor) =>
            {
                Refresh(v);
                apply(v, actor);
            };
            Refresh(start);
            return index;
        }

        /// <summary>Leitura local (quadro, prontuário, fita): mostra a dica na tela de quem apertou, nada vai pela rede.</summary>
        private void Readable(FacilityKit k, string name, Vector3 local, Vector3 size, string hover, string title, string body, AudioClip clip = null)
        {
            var src = clip != null ? DrillFx.Source(k.Root, k.Root.TransformPoint(local), 8f, false) : null;
            // a caixa de dica do jogo só cabe ~3 linhas: texto longo vira páginas, cada [E] mostra a próxima
            var pages = Paginate(body, 72);
            int page = 0;
            var trigger = DrillFx.Trigger(k.Root, "Read" + name, local, size, 0.4f, p =>
            {
                HUDManager.Instance?.DisplayTip(pages.Count > 1 ? $"{title} ({page + 1}/{pages.Count})" : title, pages[page]);
                page = (page + 1) % pages.Count;
                if (src != null && clip != null)
                {
                    src.PlayOneShot(clip, 0.8f);
                }
            });
            trigger.interactable = true;
            trigger.hoverTip = hover;
        }

        /// <summary>Quebra o texto em páginas de até <paramref name="max"/> caracteres (por linha e, se preciso, por palavra).</summary>
        private static System.Collections.Generic.List<string> Paginate(string body, int max)
        {
            var pages = new System.Collections.Generic.List<string>();
            var cur = new System.Text.StringBuilder();
            foreach (var line in (body ?? "").Split('\n'))
            {
                foreach (var word in line.Split(' '))
                {
                    if (cur.Length > 0 && cur.Length + 1 + word.Length > max)
                    {
                        pages.Add(cur.ToString().Trim());
                        cur.Clear();
                    }
                    if (cur.Length > 0 && cur[cur.Length - 1] != '\n')
                    {
                        cur.Append(' ');
                    }
                    cur.Append(word);
                }
                // fim de linha: nova linha na mesma página (se ainda couber) ou fecha a página
                if (cur.Length > max * 0.6f)
                {
                    pages.Add(cur.ToString().Trim());
                    cur.Clear();
                }
                else if (cur.Length > 0)
                {
                    cur.Append('\n');
                }
            }
            if (cur.ToString().Trim().Length > 0)
            {
                pages.Add(cur.ToString().Trim());
            }
            if (pages.Count == 0)
            {
                pages.Add("");
            }
            return pages;
        }

        private static PlayerControllerB LocalPlayer => GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;

        private static bool IsLocal(ulong actor) => LocalPlayer != null && LocalPlayer.actualClientId == actor;

        /// <summary>Barulho que atrai monstros (no host, onde a IA roda).</summary>
        private void Noise(FacilityKit k, Vector3 local, float range, float loudness)
        {
            if (Net.IsHost && RoundManager.Instance != null)
            {
                RoundManager.Instance.PlayAudibleNoise(k.Root.TransformPoint(local), range, loudness, 0, false, 0);
            }
        }

        private static void PlayAt(AudioSource a, AudioClip clip, float volume)
        {
            if (a != null && clip != null)
            {
                a.PlayOneShot(clip, volume);
            }
        }
    }
}
