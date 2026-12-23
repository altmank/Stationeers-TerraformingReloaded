using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Assets.Scripts.Networking;
using Assets.Scripts.Networking.Transports;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using Microsoft.Win32;
using Steamworks;
using UnityEngine;

namespace TerraformingReloaded.Stage8.NoSteam
{
    /// <summary>
    /// Keeps the Stage 8 client off Steam. No test launch of the game may register with Steam: steam.exe would
    /// mark the account as playing (RunningAppID) and keep it from playing on another machine meanwhile.
    ///
    /// A rendered game starts the Steam client from <c>GameManager.Awake</c>: <c>NetworkManager.Init</c>, then
    /// <c>MetaServerTransport.InitClient</c>, then <c>SteamTransport.InitClient</c>, then <c>SteamClient.Init</c>.
    /// In batch mode <c>SteamTransport.InitClient</c> returns at once; this plugin makes a rendered game take
    /// that same path, refuses every <c>SteamClient.Init</c> and <c>SteamServer.Init</c> whoever calls it,
    /// shuts the client down at once should it ever be valid, and judges the outcome for tools/Stage8/run.ps1.
    ///
    /// A plain BepInEx plugin in the client copy's <c>BepInEx\plugins</c>, so the chainloader loads it from
    /// <c>Application</c>'s static constructor, before the first scene and so before <c>GameManager.Awake</c>.
    /// A StationeersLaunchPad mod loads later. The judged line requires the game's own call to
    /// <c>SteamTransport.InitClient</c> to have been refused, which proves the order on every launch.
    /// </summary>
    [BepInPlugin(Guid, "TR Stage8 NoSteam", "0.0.1")]
    public sealed class NoSteamPlugin : BaseUnityPlugin
    {
        public const string Guid = "xceled.stationeers.terraformingreloaded.stage8.nosteam";
        private const string SteamKey = @"Software\Valve\Steam";

        private static ManualLogSource _log;
        private static readonly List<string> Refused = new List<string>();

        private readonly List<string> _patched = new List<string>();
        private string _patchError = "";
        private string _phase = "";
        private string _outDir = "";
        private bool _judgedStart;
        private bool _reportedRunning;
        private float _nextLook;

        private void Awake()
        {
            _log = Logger;
            _phase = Environment.GetEnvironmentVariable("TR_STAGE8_PHASE") ?? "unknown";
            _outDir = Environment.GetEnvironmentVariable("TR_STAGE8_OUT") ?? "";
            try
            {
                Install(new Harmony(Guid));
            }
            catch (Exception e)
            {
                _patchError = e.GetType().Name + ": " + e.Message;
            }
            _log.LogInfo("Stage8: client no Steam armed | refusing " + string.Join(", ", _patched)
                + (_patchError.Length > 0 ? " | patching failed: " + _patchError : ""));
        }

        private void Install(Harmony harmony)
        {
            HarmonyMethod refuse = new HarmonyMethod(AccessTools.Method(typeof(NoSteamPlugin), nameof(Refuse)), Priority.First);
            IEnumerable<MethodInfo> targets = new[] { AccessTools.Method(typeof(SteamTransport), nameof(SteamTransport.InitClient)) }
                .Concat(InitsOf(typeof(SteamClient)))
                .Concat(InitsOf(typeof(SteamServer)));
            foreach (MethodInfo target in targets)
            {
                harmony.Patch(target, prefix: refuse);
                _patched.Add(NameOf(target));
            }
        }

        private static IEnumerable<MethodInfo> InitsOf(Type type) =>
            type.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == "Init");

        private static string NameOf(MethodBase method) => method.DeclaringType?.Name + "." + method.Name;

        private static bool Refuse(MethodBase __originalMethod)
        {
            string name = NameOf(__originalMethod);
            Refused.Add(name);
            _log?.LogInfo("Stage8: client no Steam refused " + name);
            return false;
        }

        private bool Covers(string name) => _patched.Contains(name);

        private void Update()
        {
            if (Time.realtimeSinceStartup < _nextLook)
            {
                return;
            }
            _nextLook = Time.realtimeSinceStartup + 1f;

            if (SteamClient.IsValid)
            {
                SteamClient.Shutdown();
                Judge(false, "SteamClient.IsValid was True; SteamClient.Shutdown() called at once, IsValid now " + SteamClient.IsValid);
            }

            string running = RunningAppIds();
            if (running.Length > 0 && !_reportedRunning)
            {
                _reportedRunning = true;
                Judge(false, "Steam reports a running game: " + running);
            }

            if (_judgedStart || NetworkManager.CurrentTransport == null)
            {
                return;
            }
            _judgedStart = true;
            bool covered = _patchError.Length == 0 && Covers("SteamTransport.InitClient") && Covers("SteamClient.Init") && Covers("SteamServer.Init");
            bool gameCallRefused = Refused.Contains("SteamTransport.InitClient");
            string steamApi = Path.Combine(Path.Combine(Path.Combine(Application.dataPath, "Plugins"), "x86_64"), "steam_api64.dll");
            string appId = Path.Combine(Paths.GameRootPath, "steam_appid.txt");
            Judge(covered && gameCallRefused && !SteamClient.IsValid && running.Length == 0,
                "SteamClient.IsValid " + SteamClient.IsValid
                + " | refused before the game's first call: " + string.Join(", ", _patched) + (_patchError.Length > 0 ? " (" + _patchError + ")" : "")
                + " | calls refused: " + (Refused.Count > 0 ? string.Join(", ", Refused) : "none")
                + " | the game's transport initialised " + NetworkManager.CurrentTransport.IsInitialised
                + " | steam_api64.dll in the install " + File.Exists(steamApi)
                + " | steam_appid.txt in the install " + File.Exists(appId)
                + " | RunningAppID " + (running.Length > 0 ? running : "0 in every user hive readable here"));
        }

        /// <summary>Every non-zero RunningAppID under Software\Valve\Steam, in the current user's hive and every loaded one.</summary>
        private static string RunningAppIds()
        {
            List<string> found = new List<string>();
            try
            {
                Look(Registry.CurrentUser, "HKCU", found);
                foreach (string sid in Registry.Users.GetSubKeyNames())
                {
                    using RegistryKey hive = Registry.Users.OpenSubKey(sid);
                    if (hive != null)
                    {
                        Look(hive, @"HKU\" + sid, found);
                    }
                }
            }
            catch (Exception e)
            {
                found.Add("the registry could not be read: " + e.Message);
            }
            return string.Join("; ", found.ToArray());
        }

        private static void Look(RegistryKey root, string label, List<string> found)
        {
            using RegistryKey steam = root.OpenSubKey(SteamKey);
            object value = steam?.GetValue("RunningAppID");
            if (value != null && Convert.ToInt64(value) != 0)
            {
                found.Add(label + @"\" + SteamKey + @"\RunningAppID = " + value);
            }
        }

        /// <summary>A judged line for run.ps1, in the log and, unbuffered, in the run's folder.</summary>
        private void Judge(bool pass, string details)
        {
            string line = "judged client no Steam " + _phase + " " + (pass ? "PASS" : "FAIL") + " | " + details;
            if (pass)
            {
                _log.LogInfo("Stage8: client " + line);
            }
            else
            {
                _log.LogError("Stage8: client " + line);
            }
            if (_outDir.Length == 0)
            {
                return;
            }
            try
            {
                File.AppendAllText(Path.Combine(_outDir, "client-nosteam.txt"), line + Environment.NewLine);
            }
            catch (Exception e)
            {
                _log.LogError("Stage8: client no Steam could not write its judged copy: " + e.Message);
            }
        }
    }
}
