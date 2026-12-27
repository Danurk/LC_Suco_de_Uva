using BowserMod.Assets;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace BowserMod.World
{
    /// <summary>
    /// O sinal ruim das Backrooms: o walkie-talkie funciona, mas com chiado (fraco com o rádio ligado, forte quando
    /// alguém fala e um dos lados está lá dentro), e o monitor da nave ganha um granulado enquanto mostra alguém lá.
    /// O granulado troca de grão, nunca de brilho: a média da tela fica igual, sem clarões (risco de epilepsia).
    /// </summary>
    internal class BackroomsSignal : MonoBehaviour
    {
        private const int NoiseSize = 128;
        private const float GrainStep = 1f / 12f;
        private const float IdleStatic = 0.25f;
        private const float MuffledVoiceHz = 1800f;

        private AudioSource radio;
        private RawImage grain;
        private GameObject preview;
        private RawImage previewImage;

        /// <summary>Tecla de teste: mostra aqui mesmo o que o monitor da nave está vendo.</summary>
        public static bool Preview;
        private float nextGrain;

        public static void Create(GameObject host)
        {
            // uma prévia antiga (de antes de sair da partida) ficava órfã na tela e o Insert não a tirava mais
            Preview = false;
            var old = GameObject.Find("BowserMod.MonitorPreview");
            if (old != null)
            {
                Destroy(old);
            }
            host.AddComponent<BackroomsSignal>();
        }

        private void OnDestroy()
        {
            if (preview != null)
            {
                Destroy(preview);
            }
        }

        private static PlayerControllerB Listener
        {
            get
            {
                var local = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
                return local != null && local.isPlayerDead && local.spectatedPlayerScript != null ? local.spectatedPlayerScript : local;
            }
        }

        /// <summary>Se a voz de "speaker" chega a quem escuta pelo rádio, com um dos lados nas Backrooms.</summary>
        public static bool BadSignal(PlayerControllerB speaker, PlayerControllerB listener) =>
            speaker != listener && speaker.speakingToWalkieTalkie && listener.holdingWalkieTalkie &&
            (BackroomsManager.IsIn(speaker.transform.position) || BackroomsManager.IsIn(listener.transform.position));

        private void Update()
        {
            var sor = StartOfRound.Instance;
            var listener = Listener;
            if (sor == null || listener == null)
            {
                return;
            }
            UpdateRadio(sor, listener);
            UpdateMonitor(sor);
            UpdatePreview(sor);
        }

        private void LateUpdate()
        {
            var sor = StartOfRound.Instance;
            if (Preview && sor != null && sor.mapScreen != null && sor.mapScreen.mapCamera != null)
            {
                // o jogo só liga a câmera do radar com alguém na nave
                sor.mapScreen.mapCamera.enabled = true;
            }
        }

        private void UpdatePreview(StartOfRound sor)
        {
            if (!Preview)
            {
                if (preview != null && preview.activeSelf)
                {
                    preview.SetActive(false);
                }
                return;
            }
            if (preview == null)
            {
                preview = new GameObject("BowserMod.MonitorPreview");
                preview.transform.SetParent(transform, false);
                var canvas = preview.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 160;
                previewImage = new GameObject("Image", typeof(RectTransform)).AddComponent<RawImage>();
                previewImage.transform.SetParent(preview.transform, false);
                previewImage.raycastTarget = false;
                var r = previewImage.rectTransform;
                r.anchorMin = r.anchorMax = r.pivot = new Vector2(1f, 1f);
                r.anchoredPosition = new Vector2(-20f, -20f);
                r.sizeDelta = new Vector2(640f, 480f);
            }
            preview.SetActive(true);
            if (sor.mapScreen != null && sor.mapScreen.mapCamera != null)
            {
                previewImage.texture = sor.mapScreen.mapCamera.targetTexture;
            }
        }

        private void UpdateRadio(StartOfRound sor, PlayerControllerB listener)
        {
            float level = 0f;
            if (listener.holdingWalkieTalkie)
            {
                if (BackroomsManager.IsIn(listener.transform.position))
                {
                    level = IdleStatic;
                }
                foreach (var p in sor.allPlayerScripts)
                {
                    if (p != null && p.isPlayerControlled && BadSignal(p, listener))
                    {
                        // o sinal vai e volta devagar por cima da voz
                        level = 0.6f + 0.4f * Mathf.PerlinNoise(Time.time * 0.8f, 3.1f);
                        break;
                    }
                }
            }
            if (radio == null)
            {
                radio = gameObject.AddComponent<AudioSource>();
                radio.playOnAwake = false;
                radio.loop = true;
                radio.spatialBlend = 0f;
                radio.volume = 0f;
                radio.clip = MakeStatic();
            }
            radio.volume = Mathf.MoveTowards(radio.volume, level * ModConfig.BackroomsRadioStatic.Value, Time.deltaTime * 3f);
            if (radio.volume > 0f && !radio.isPlaying)
            {
                radio.outputAudioMixerGroup = ModAudio.MixerGroup;
                radio.Play();
            }
            else if (radio.volume <= 0f && radio.isPlaying)
            {
                radio.Stop();
            }
        }

        private void UpdateMonitor(StartOfRound sor)
        {
            var map = sor.mapScreen;
            float strength = ModConfig.BackroomsCameraStatic.Value;
            bool on = strength > 0f && map != null && map.targetedPlayer != null && BackroomsManager.IsIn(map.targetedPlayer.transform.position);
            if (grain == null)
            {
                if (!on || map.headMountedCamUI == null)
                {
                    return;
                }
                BuildGrain(map);
            }
            if (grain.enabled != on)
            {
                grain.enabled = on;
            }
            if (on && Time.time >= nextGrain)
            {
                nextGrain = Time.time + GrainStep;
                grain.color = new Color(1f, 1f, 1f, Mathf.Clamp01(strength));
                grain.uvRect = new Rect(Random.value, Random.value, 2f, 2f);
            }
        }

        /// <summary>Por cima de tudo na tela do monitor (o mapa e a câmera da cabeça dividem o mesmo canvas).</summary>
        private void BuildGrain(ManualCameraRenderer map)
        {
            var parent = map.headMountedCamUI.canvas != null ? map.headMountedCamUI.canvas.transform : map.headMountedCamUI.transform;
            var go = new GameObject("BowserMod.MonitorGrain", typeof(RectTransform));
            go.layer = map.headMountedCamUI.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.transform.SetAsLastSibling();
            grain = go.AddComponent<RawImage>();
            grain.raycastTarget = false;
            grain.texture = MakeGrain();
            var r = grain.rectTransform;
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
            Plugin.Log.LogInfo($"Backrooms: monitor grain added to '{parent.name}'.");
        }

        private static Texture2D MakeGrain()
        {
            var rng = new System.Random(0x4243);
            var px = new Color32[NoiseSize * NoiseSize];
            for (int i = 0; i < px.Length; i++)
            {
                // cinza em volta do meio: o conjunto não clareia nem escurece de um quadro para o outro
                byte v = (byte)rng.Next(70, 190);
                px[i] = new Color32(v, v, v, 255);
            }
            var tex = new Texture2D(NoiseSize, NoiseSize, TextureFormat.RGBA32, false) { name = "MonitorGrain", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        /// <summary>Chiado de rádio: ruído sem os graves e sem os agudos, em laço de 3 s.</summary>
        private static AudioClip MakeStatic()
        {
            const int rate = 44100;
            var rng = new System.Random(0x4243);
            var data = new float[rate * 3];
            float low = 0f, slow = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float white = (float)rng.NextDouble() * 2f - 1f;
                low += 0.5f * (white - low);
                slow += 0.02f * (low - slow);
                data[i] = (low - slow) * 0.8f;
            }
            // emenda do laço
            const int fade = 2000;
            for (int i = 0; i < fade; i++)
            {
                float k = i / (float)fade;
                data[i] = Mathf.Lerp(data[data.Length - fade + i], data[i], k);
            }
            var clip = AudioClip.Create("backrooms_radio_static", data.Length - fade, 1, rate, false);
            System.Array.Resize(ref data, data.Length - fade);
            clip.SetData(data, 0);
            return clip;
        }
    }

    [HarmonyPatch]
    internal static class BackroomsSignalPatches
    {
        private static readonly AccessTools.FieldRef<ManualCameraRenderer, bool> ScreenOn =
            AccessTools.FieldRefAccess<ManualCameraRenderer, bool>("screenEnabledOnLocalClient");

        /// <summary>Com o alvo nas Backrooms, a linha até a saída vem da planta do labirinto.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(ManualCameraRenderer), "SetLineToExitFromRadarTarget")]
        private static bool BeforeExitLine(ManualCameraRenderer __instance)
        {
            var target = __instance.targetedPlayer;
            var backrooms = BackroomsManager.Instance;
            if (backrooms == null || target == null || !BackroomsManager.IsIn(target.transform.position))
            {
                return true;
            }
            backrooms.UpdateMonitorLine(__instance, ScreenOn(__instance) || BackroomsSignal.Preview);
            return false;
        }

        /// <summary>A voz pelo rádio com sinal ruim sai mais abafada que no rádio normal.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.UpdatePlayerVoiceEffects))]
        private static void AfterVoiceEffects(StartOfRound __instance)
        {
            var local = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            if (local == null)
            {
                return;
            }
            var listener = local.isPlayerDead && local.spectatedPlayerScript != null ? local.spectatedPlayerScript : local;
            foreach (var p in __instance.allPlayerScripts)
            {
                if (p == null || p == local || !p.isPlayerControlled || p.currentVoiceChatAudioSource == null || !BackroomsSignal.BadSignal(p, listener))
                {
                    continue;
                }
                // um dentro e outro fora das Backrooms: sem voz nenhuma, só a estática (a não ser que a config deixe passar)
                if (!ModConfig.BackroomsRadioVoice.Value && !local.isPlayerDead
                    && BackroomsManager.IsIn(p.transform.position) != BackroomsManager.IsIn(listener.transform.position) && p.voicePlayerState != null)
                {
                    p.voicePlayerState.Volume = 0f;
                    continue;
                }
                var occlude = p.currentVoiceChatAudioSource.GetComponent<OccludeAudio>();
                if (occlude != null)
                {
                    occlude.lowPassOverride = 1800f;
                }
            }
        }
    }
}
