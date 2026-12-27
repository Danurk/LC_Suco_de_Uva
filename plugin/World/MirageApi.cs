using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace BowserMod.World
{
    /// <summary>
    /// What we use of the mod Mirage, all of it public there: the picker of a recording on this machine and the component that streams it to everybody.
    /// By reflection, because its 1.18 and 1.29 are built differently and ask for an F# of their own. Whatever is not as expected throws here, once.
    /// </summary>
    internal sealed class MirageApi
    {
        internal readonly Type StreamType;
        private readonly MethodInfo create, select, send, some, isReady, config, settings, selectionTask, streamTask;
        private readonly PropertyInfo result, value, audio, sender, allow, mute, volume, hearAlive, chance;

        private static MethodInfo Method(Type t, string name, bool isStatic, int count) =>
            t.GetMethods(BindingFlags.Public | (isStatic ? BindingFlags.Static : BindingFlags.Instance)).Single(m => m.Name == name && m.GetParameters().Length == count);

        private static PropertyInfo Property(Type t, string name, Type expected)
        {
            var p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            return p != null && p.CanRead && (expected == null || p.PropertyType == expected) ? p : throw new MissingMemberException(t.FullName, name);
        }

        internal MirageApi(Assembly mirage)
        {
            var rec = mirage.GetType("Mirage.Domain.Audio.Recording", true);
            var cfg = mirage.GetType("Mirage.Domain.Config", true);
            var prefs = mirage.GetType("Mirage.Domain.Setting", true);
            StreamType = mirage.GetType("Mirage.Unity.AudioStream+AudioStream", true);
            create = Method(rec, "RecordingManager", true, 0);
            select = Method(rec, "getRecording", true, 1);
            send = Method(StreamType, "StreamOpusFromFile", false, 1);
            selectionTask = Method(select.ReturnType, "AsTask", false, 0);
            streamTask = Method(send.ReturnType, "AsTask", false, 0);
            result = selectionTask.ReturnType.GetProperty("Result");
            value = Property(result.PropertyType, "Value", typeof(string));
            audio = Property(StreamType, "AudioSource", typeof(UnityEngine.AudioSource));
            sender = Property(StreamType, "AllowedSenderId", null);
            some = Method(sender.PropertyType, "Some", true, 1);
            isReady = Method(cfg, "isConfigReady", true, 0);
            config = Method(cfg, "getConfig", true, 0);
            settings = Method(prefs, "getSettings", true, 0);
            chance = Property(config.ReturnType, "nonMaskedMimicChance", typeof(int));
            hearAlive = Property(config.ReturnType, "enableMimicVoiceWhileAlive", typeof(bool));
            allow = Property(settings.ReturnType, "allowRecordVoice", typeof(bool));
            volume = Property(settings.ReturnType, "localPlayerVolume", typeof(float));
            mute = settings.ReturnType.GetProperty("muteVoiceMimic"); // the older one has no such switch
        }

        internal bool Ready => (bool)isReady.Invoke(null, null);

        /// <summary>Host's setting: on how many tries out of a hundred a monster other than the Masked speaks.</summary>
        internal int Chance => (int)chance.GetValue(config.Invoke(null, null));

        /// <summary>Host's setting: does one hear one's own voice while alive?</summary>
        internal bool HearAlive => (bool)hearAlive.GetValue(config.Invoke(null, null));

        internal bool MaySend => settings.Invoke(null, null) is object s && (bool)allow.GetValue(s);

        internal bool Muted => settings.Invoke(null, null) is object s && mute?.GetValue(s) is true;

        internal float OwnVolume => settings.Invoke(null, null) is object s ? (float)volume.GetValue(s) : 1f;

        internal void SetAudio(object stream, UnityEngine.AudioSource source) => audio.SetValue(stream, source);

        internal void Authorize(object stream, ulong client) => sender.SetValue(stream, some.Invoke(null, new object[] { client }));

        /// <summary>Draws one recording of this machine's own player, never the same twice in a row; null when there is none.</summary>
        internal Func<Task<string>> Picker()
        {
            var manager = create.Invoke(null, null);
            return async () =>
            {
                var task = (Task)selectionTask.Invoke(select.Invoke(null, new[] { manager }), null);
                await task;
                var picked = result.GetValue(task); // F#'s None is null
                return picked == null ? null : (string)value.GetValue(picked);
            };
        }

        internal Task Stream(object stream, string file) => (Task)streamTask.Invoke(send.Invoke(stream, new object[] { file }), null);
    }
}
