using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts.Atmospherics;
using Cysharp.Threading.Tasks;
using Source = TerraformingReloaded.Comets.CometVoicesCheck.Source;

/// <summary>
/// Applies the mod's real patch set to the installed game's real Assembly-CSharp, outside the game.
/// Proves that every patch target still exists with the expected shape and that the rewritten IL
/// compiles. It cannot prove behaviour: nothing here runs a simulation tick.
///
/// Run after a game update, before launching the game:  tools\PatchCheck\run.ps1
/// </summary>
internal static class Program
{
    private static string[] _probe;

    private static int Main(string[] args)
    {
        string game = args.Length > 0 ? args[0]
            : Environment.GetEnvironmentVariable("STATIONEERS_DIR")
            ?? @"C:\Program Files (x86)\Steam\steamapps\common\Stationeers";
        string mod = args.Length > 1 ? args[1]
            : Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\..\src\bin\Release"));

        _probe = new[]
        {
            mod,
            Path.Combine(game, @"rocketstation_Data\Managed"),
            Path.Combine(game, @"BepInEx\core"),
            Path.Combine(game, @"BepInEx\plugins\StationeersLaunchPad"),
        };
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        return Run();
    }

    // Separate so the game and mod types resolve after the resolver is installed.
    private static int Run()
    {
        var report = TerraformingReloaded.Patching.Patcher.Apply(new HarmonyLib.Harmony("patchcheck"));

        Console.WriteLine();
        Console.WriteLine("armed:   " + report.Armed);
        foreach (string line in report.Applied) Console.WriteLine("applied: " + line);
        // Outside Unity the CLR refuses to compile any method that reaches a Unity native call
        // ("ECall methods must be packaged into a system module"). Harmony only gets that far once
        // the target was found and the patch body bound to it, so for those parts that is all this
        // tool can vouch for; the rest needs the game.
        // Armed needs the save guard, which is one of the parts that cannot compile here, so judge
        // the conversion of the tank methods instead.
        Console.WriteLine("tank:    " + (report.TankConverted ? "all 7 methods converted" : "NOT converted"));
        int failures = report.TankConverted ? 0 : 1;
        foreach (string line in report.Failed)
        {
            string name = line.Split(':')[0];
            bool needsUnity = report.Errors.TryGetValue(name, out Exception error)
                && error.ToString().Contains("ECall methods must be packaged");
            if (needsUnity)
            {
                Console.WriteLine("bound:   " + name + " (target found, patch body fits; compiling it needs Unity)");
            }
            else
            {
                Console.WriteLine("FAILED:  " + line);
                failures++;
            }
        }

        // Force each patched method through the JIT so invalid IL surfaces here, not in the game.
        var harmonyPatched = HarmonyLib.Harmony.GetAllPatchedMethods().ToList();
        Console.WriteLine("patched methods: " + harmonyPatched.Count);
        foreach (MethodBase method in harmonyPatched)
        {
            Console.WriteLine("  " + method.DeclaringType.Name + "." + method.Name);
        }

        // The world is never marked allowed here, so Enabled() is false and the rewritten methods
        // take their vanilla path. Calling one proves the rewrite produced runnable code.
        try
        {
            Assets.Scripts.PlanetaryAtmosphereSimulation.AddEnergy(new Assets.Scripts.Atmospherics.MoleEnergy(1.0));
            Assets.Scripts.PlanetaryAtmosphereSimulation.RemoveEnergy(new Assets.Scripts.Atmospherics.MoleEnergy(1.0));
            Console.WriteLine("rewritten AddEnergy/RemoveEnergy ran");
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED:  calling a rewritten method: " + e);
            failures++;
        }

        double moon = TerraformingReloaded.Patching.Climate.EquilibriumKelvin(1367.0, 0.3);
        double mimas = TerraformingReloaded.Patching.Climate.EquilibriumKelvin(15.0, 0.3);
        Console.WriteLine($"airless settle temperature: Moon-like {moon:0.0} K, Saturn-like {mimas:0.0} K");
        if (Math.Abs(moon - 254.8) > 1.0)
        {
            Console.WriteLine("FAILED:  equilibrium temperature is off");
            failures++;
        }

        // Patcher applies the extras only once the save guard is on, which cannot compile here, so
        // the trace gas transpiler is applied on its own to prove its target and its one rewrite.
        try
        {
            TerraformingReloaded.Patching.TraceGases.Apply(new HarmonyLib.Harmony("patchcheck.tracegases"));
            Console.WriteLine("applied: trace gases gather (the outdoor lerp's one take rewritten)");
        }
        catch (Exception e) when (e.ToString().Contains("ECall methods must be packaged"))
        {
            Console.WriteLine("bound:   trace gases gather (target found, one take rewritten; compiling it needs Unity)");
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED:  trace gases gather: " + e.Message);
            failures++;
        }

        string gathering = TerraformingReloaded.Patching.TraceGases.CheckArithmetic();
        Console.WriteLine("trace gas gathering arithmetic: " + (gathering ?? "conserves and holds its bounds"));
        if (gathering != null)
        {
            Console.WriteLine("FAILED:  trace gas gathering arithmetic");
            failures++;
        }

        // Storm bounds: the rule by hand and across a grid, then wrong rules it must catch.
        string bounds = TerraformingReloaded.Patching.StormBounds.Check();
        failures += Judge(bounds == null, "storm bounds: " + (bounds ?? "a storm stops at the floor and ceiling, never moves a planet already past them, and leaves everything else alone"));
        var wrongBounds = new (string What, Func<TerraformingReloaded.Patching.StormBounds, double, double, double> Rule)[]
        {
            ("clamping the whole temperature, which raises a planet already below the floor",
                (b, t, e) => Math.Min(Math.Max(t, b.FloorKelvin ?? double.MinValue), b.CeilingKelvin ?? double.MaxValue)),
            ("ignoring the bounds", (b, t, e) => t),
            ("taking the storm out entirely while a bound is set", (b, t, e) => b.IsOff ? t : t - e),
            ("swapping floor and ceiling", (b, t, e) => new TerraformingReloaded.Patching.StormBounds(b.CeilingKelvin, b.FloorKelvin).Limit(t, e)),
        };
        foreach (var wrong in wrongBounds)
        {
            string caught = TerraformingReloaded.Patching.StormBounds.Check(wrong.Rule);
            failures += Judge(caught != null, "storm bounds check fails " + wrong.What + (caught != null ? ": " + caught : ""));
        }

        // Gas released in space. The shape check proves the places space gas reaches the planet are
        // still exactly where the rule expects. This runtime's mscorlib has no System.Span, so it
        // cannot open the body of the mixing method at all; the check is handed a counter that reads
        // the same assembly file with Mono.Cecil instead. Patching the method needs Unity's runtime,
        // so that part is only bound here.
        try
        {
            TerraformingReloaded.Patching.Space.CheckShape(CecilCalls);
            Console.WriteLine("checked: gas lost in space (lerp, mixing share and removal each give once; Atmosphere gives twice)");
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED:  gas lost in space, shape: " + e.Message);
            failures++;
        }
        try
        {
            TerraformingReloaded.Patching.Space.Apply(new HarmonyLib.Harmony("patchcheck.space"));
            Console.WriteLine("applied: gas lost in space");
        }
        catch (Exception e) when (e.ToString().Contains("ECall methods must be packaged") || e.ToString().Contains("System.Span"))
        {
            Console.WriteLine("bound:   gas lost in space (patching the mixing needs Unity's runtime)");
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED:  gas lost in space: " + e.Message);
            failures++;
        }

        // The counter the game uses opens method bodies through the runtime, which works here only
        // for methods with no Span in them. For those it must agree with Mono.Cecil exactly, and the
        // shape check must refuse a game that gives to the planet one more time than expected.
        try
        {
            Type atmosphere = typeof(Assets.Scripts.Atmospherics.Atmosphere);
            Type simulation = typeof(Assets.Scripts.PlanetaryAtmosphereSimulation);
            MethodInfo give = HarmonyLib.AccessTools.DeclaredMethod(simulation, "GiveToGlobal", new[] { typeof(Assets.Scripts.Atmospherics.GasMixture) });
            MethodInfo inSpace = HarmonyLib.AccessTools.DeclaredMethod(simulation, "IsInSpaceAtmosphere", new[] { typeof(Assets.Scripts.GridSystem.WorldGrid) });
            MethodInfo take = HarmonyLib.AccessTools.DeclaredMethod(simulation, "TakeGlobalGasMix", new[] { typeof(Assets.Scripts.Atmospherics.VolumeLitres) });
            MethodInfo lerp = HarmonyLib.AccessTools.DeclaredMethod(atmosphere, "LerpToGlobalAtmosphere", Type.EmptyTypes);
            MethodInfo share = HarmonyLib.AccessTools.DeclaredMethod(atmosphere, "GiveAtmospheresMixInWorld", Type.EmptyTypes);
            MethodInfo deregister = HarmonyLib.AccessTools.DeclaredMethod(typeof(Assets.Scripts.Atmospherics.AtmosphericsManager), "Deregister", new[] { atmosphere });
            var pairs = new (MethodInfo Method, MethodInfo Target)[] { (lerp, give), (lerp, inSpace), (lerp, take), (share, give), (deregister, give), (deregister, inSpace) };
            string disagree = null;
            foreach (var pair in pairs)
            {
                int runtime = TerraformingReloaded.Patching.Space.CountCalls(pair.Method, pair.Target);
                int cecil = CecilCalls(pair.Method, pair.Target);
                if (runtime != cecil)
                {
                    disagree = $"{pair.Method.Name} calls {pair.Target.Name}: runtime counter {runtime}, Mono.Cecil {cecil}";
                }
            }
            bool refused = false;
            try
            {
                TerraformingReloaded.Patching.Space.CheckShape((m, t) => CecilCalls(m, t) + (m.Name == "GiveAtmospheresMixInWorld" && t.Name == "GiveToGlobal" ? 1 : 0));
            }
            catch (InvalidOperationException)
            {
                refused = true;
            }
            if (disagree != null || !refused)
            {
                Console.WriteLine("FAILED:  gas lost in space, call counter: " + (disagree ?? "a game that gives to the planet once more was not refused"));
                failures++;
            }
            else
            {
                Console.WriteLine("checked: gas lost in space counter agrees with Mono.Cecil on " + pairs.Length + " pairs, and an extra give is refused");
            }
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED:  gas lost in space, call counter: " + e.Message);
            failures++;
        }

        string ledger = TerraformingReloaded.Patching.Space.CheckLedger();
        Console.WriteLine("gas lost in space running total: " + (ledger ?? "counts only while marked, per thread, keeps every add, and a planet reset zeroes it"));
        if (ledger != null)
        {
            Console.WriteLine("FAILED:  gas lost in space running total");
            failures++;
        }

        // Rain to snow and back. The switch the tick asks for is held and made on the main thread;
        // the holding is checked here, the patches only bound, since the update they hook needs Unity.
        try
        {
            TerraformingReloaded.Patching.WeatherSwitch.Apply(new HarmonyLib.Harmony("patchcheck.weatherswitch"));
            Console.WriteLine("applied: weather switch on the main thread");
        }
        catch (Exception e) when (e.ToString().Contains("ECall methods must be packaged"))
        {
            Console.WriteLine("bound:   weather switch on the main thread (target found, patch body fits; compiling it needs Unity)");
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED:  weather switch on the main thread: " + e.Message);
            failures++;
        }
        string weather = TerraformingReloaded.Patching.WeatherSwitch.Check();
        Console.WriteLine("weather switch: " + (weather ?? "held as one switch, made once, dropped when the weather it stops has ended, a later one replaces an earlier"));
        if (weather != null)
        {
            Console.WriteLine("FAILED:  weather switch");
            failures++;
        }

        failures += CheckRockets();
        failures += CheckPlanetFire();
        failures += CheckComets();
        failures += CheckCelestial();
        failures += CheckCometMap();
        failures += CheckCometSky();
        failures += CheckSafePoint();
        failures += CheckSizeConfig();
        failures += CheckSaveOver();
        failures += CheckFireControl();

        Console.WriteLine(failures == 0 ? "OK" : failures + " problem(s)");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// The game's own call count, read from the assembly file rather than through the runtime. The
    /// method is found by its metadata token, which is the same number in both views of one file;
    /// a call matches when its declaring type, name and parameter types are the target's.
    /// </summary>
    private static readonly System.Collections.Generic.Dictionary<string, object> Modules = new System.Collections.Generic.Dictionary<string, object>();

    private static int CecilCalls(MethodBase method, MethodInfo target)
    {
        // Read once per file. Held in an object so that Program's own static initialiser, which
        // runs before the assembly resolver is installed, never has to load Mono.Cecil.
        string path = method.Module.FullyQualifiedName;
        if (!Modules.TryGetValue(path, out object read))
        {
            read = Mono.Cecil.ModuleDefinition.ReadModule(path);
            Modules[path] = read;
        }
        Mono.Cecil.ModuleDefinition module = (Mono.Cecil.ModuleDefinition)read;
        Mono.Cecil.MethodDefinition definition = module.LookupToken(method.MetadataToken) as Mono.Cecil.MethodDefinition;
        if (definition == null)
        {
            throw new InvalidOperationException("Mono.Cecil did not find " + method.DeclaringType + "." + method.Name + " by its token");
        }
        if (!definition.HasBody)
        {
            return 0;
        }
        string declaring = target.DeclaringType.FullName.Replace('+', '/');
        string[] parameters = target.GetParameters().Select(p => p.ParameterType.FullName.Replace('+', '/')).ToArray();
        return definition.Body.Instructions.Count(i =>
            (i.OpCode == Mono.Cecil.Cil.OpCodes.Call || i.OpCode == Mono.Cecil.Cil.OpCodes.Callvirt)
            && i.Operand is Mono.Cecil.MethodReference called
            && called.Name == target.Name
            && called.DeclaringType.FullName == declaring
            && called.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(parameters));
    }

    /// <summary>
    /// Rocket engines burn completely. The shape check reads the engine's burn with Mono.Cecil and
    /// must find the shipped rate; it must refuse an engine that burns twice or works its rate out;
    /// the patch must go in (or bind, where compiling needs Unity); and with no world running the
    /// rate an engine is handed must be the shipped one. Then the game's own combustion is run on a
    /// free chamber at both rates, which is the outcome the setting exists for: what is left over
    /// in the exhaust.
    /// </summary>
    private static int CheckRockets()
    {
        int failures = 0;
        double shipped = double.NaN;
        try
        {
            shipped = TerraformingReloaded.Patching.Rockets.CheckShape(CecilBody);
            Console.WriteLine("checked: rocket combustion (one constant rate, " + shipped.ToString("R", CultureInfo.InvariantCulture) + ", into the engine's one TryCombust)");
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED:  rocket combustion, shape: " + e.Message);
            failures++;
        }

        // Two game builds the rule must refuse: an engine that burns twice, and one that works its rate out.
        var mutations = new (string What, Func<IList<KeyValuePair<OpCode, object>>, IList<KeyValuePair<OpCode, object>>> Change)[]
        {
            ("burns twice", body =>
            {
                int at = TerraformingReloaded.Patching.Rockets.RateSite(body, TryCombustMethod());
                List<KeyValuePair<OpCode, object>> twice = body.ToList();
                twice.InsertRange(at + 3, body.Skip(at).Take(3));
                return twice;
            }),
            ("works its rate out", body =>
            {
                int at = TerraformingReloaded.Patching.Rockets.RateSite(body, TryCombustMethod());
                List<KeyValuePair<OpCode, object>> worked = body.ToList();
                worked[at] = new KeyValuePair<OpCode, object>(OpCodes.Ldloc_0, null);
                return worked;
            }),
        };
        foreach (var mutation in mutations)
        {
            bool refused = false;
            try
            {
                TerraformingReloaded.Patching.Rockets.CheckShape(m => mutation.Change(CecilBody(m)));
            }
            catch (InvalidOperationException)
            {
                refused = true;
            }
            Console.WriteLine((refused ? "checked: rocket combustion refuses an engine that " : "FAILED:  rocket combustion accepted an engine that ") + mutation.What);
            if (!refused)
            {
                failures++;
            }
        }

        try
        {
            TerraformingReloaded.Patching.Rockets.Apply(new HarmonyLib.Harmony("patchcheck.rockets"));
            Console.WriteLine("applied: rocket combustion (the engine's one rate rewritten)");
        }
        catch (Exception e) when (e.ToString().Contains("ECall methods must be packaged"))
        {
            Console.WriteLine("bound:   rocket combustion (target found, one rate rewritten; compiling it needs Unity)");
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED:  rocket combustion: " + e.Message);
            failures++;
        }

        double offWorld = TerraformingReloaded.Patching.Rockets.CombustionRate();
        bool vanilla = offWorld.Equals(shipped) && offWorld.Equals(TerraformingReloaded.Patching.Rockets.ShippedRate);
        Console.WriteLine((vanilla ? "checked: " : "FAILED:  ") + "with no world running an engine burns at " + offWorld.ToString("R", CultureInfo.InvariantCulture)
            + ", the shipped rate, so the rated thrust worked out at load is the game's own");
        if (!vanilla)
        {
            failures++;
        }

        try
        {
            failures += RocketBurns(shipped);
        }
        catch (Exception e) when (e.ToString().Contains("ECall methods must be packaged"))
        {
            Console.WriteLine("skipped: rocket burns (the game's combustion needs Unity here; LiveCheck -Rockets runs it)");
        }
        return failures;
    }

    /// <summary>
    /// The game's own combustion on a free chamber of propellant, at the shipped rate and
    /// at a complete burn: a 2:1 methane and oxygen mix, the 68 % methane mix the docs recommend, an
    /// oxygen-rich mix, and hydrazine on its own.
    /// </summary>
    private static int RocketBurns(double shipped)
    {
        int failures = 0;
        double least = Chemistry.MINIMUM_QUANTITY_MOLES.ToDouble();
        double complete = TerraformingReloaded.Patching.Rockets.CompleteBurn;
        CultureInfo c = CultureInfo.InvariantCulture;
        const Chemistry.GasType Ch4 = Chemistry.GasType.Methane;
        const Chemistry.GasType O2 = Chemistry.GasType.Oxygen;
        const Chemistry.GasType N2h4 = Chemistry.GasType.Hydrazine;

        foreach (double methane in new[] { 2.0 / 3.0, 0.68 })
        {
            double oxygen = 10.0 * (1.0 - methane);
            Dictionary<Chemistry.GasType, double> on = Burn(complete, (Ch4, 10.0 * methane), (O2, oxygen));
            Dictionary<Chemistry.GasType, double> off = Burn(shipped, (Ch4, 10.0 * methane), (O2, oxygen));
            double expected = oxygen * (1.0 - shipped);
            failures += Judge(on[O2] < least && Math.Abs(off[O2] - expected) < 1e-9, string.Format(c,
                "{0:0.###} methane premix, 10 mol: oxygen left {1:G4} mol burning completely, {2:G4} mol as shipped (expected {3:G4})",
                methane, on[O2], off[O2], expected));
        }

        Dictionary<Chemistry.GasType, double> rich = Burn(complete, (Ch4, 5.0), (O2, 5.0));
        failures += Judge(rich[Ch4] < least && Math.Abs(rich[O2] - 2.5) < 1e-9, string.Format(c,
            "half methane, half oxygen, 10 mol, burning completely: methane left {0:G4} mol, oxygen left {1:G6} mol (the 2.5 mol excess)", rich[Ch4], rich[O2]));

        Dictionary<Chemistry.GasType, double> hydrazineOn = Burn(complete, (N2h4, 10.0));
        Dictionary<Chemistry.GasType, double> hydrazineOff = Burn(shipped, (N2h4, 10.0));
        failures += Judge(hydrazineOn[N2h4] < least && Math.Abs(hydrazineOff[N2h4] - 10.0 * (1.0 - shipped)) < 1e-9, string.Format(c,
            "hydrazine, 10 mol: left {0:G4} mol burning completely, {1:G4} mol as shipped", hydrazineOn[N2h4], hydrazineOff[N2h4]));
        return failures;
    }

    /// <summary>
    /// The planet's air burns. The shape check must find every copy of the planet's air going
    /// through the one method the hold-back watches, and refuse a game with one more; the patch must
    /// go in (or bind, where patching the mixing needs Unity); the rule must pass its own check on the
    /// game's types (Appendix H, cases 1 to 20); and each of twelve broken rules must fail it.
    /// </summary>
    private static int CheckPlanetFire()
    {
        int failures = 0;
        try
        {
            TerraformingReloaded.Patching.PlanetCombustion.CheckShape(CecilCalls);
            Console.WriteLine("checked: planet fire (the exchange take, a new cell, the mixing take and the read-only copy each copy the planet's air once, through GasMixtureHelper.Create)");
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED:  planet fire, shape: " + e.Message);
            failures++;
        }
        bool refused = false;
        try
        {
            TerraformingReloaded.Patching.PlanetCombustion.CheckShape((m, t) => CecilCalls(m, t) + (m.Name == "TakeGlobalGasMix" ? 1 : 0));
        }
        catch (InvalidOperationException)
        {
            refused = true;
        }
        failures += Judge(refused, "planet fire refuses a game whose exchange take copies the planet's air twice");

        // The install runs the shipped rule's own check first, and the shipped rule calls the game's
        // rate, which needs Unity's mscorlib; patching the mixing for the spark needs Unity's runtime
        // too. So the install is expected to stop on one of those here, and the hold-back postfix is
        // bound to its target on its own to prove it fits.
        try
        {
            TerraformingReloaded.Patching.PlanetCombustion.Apply(new HarmonyLib.Harmony("patchcheck.planetfire"), CecilCalls);
            Console.WriteLine("applied: planet fire");
        }
        catch (Exception e) when (e.ToString().Contains("ECall methods must be packaged") || e.ToString().Contains("System.Span") || e.ToString().Contains("System.Math.Clamp"))
        {
            Console.WriteLine("bound:   planet fire install (stops on what needs Unity's runtime: " + (e.ToString().Contains("Math.Clamp") ? "the game's rate, Math.Clamp" : "the mixing, a Span") + ")");
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED:  planet fire: " + e.Message);
            failures++;
        }
        try
        {
            MethodInfo create = TerraformingReloaded.Patching.PlanetCombustion.CheckShape(CecilCalls);
            new HarmonyLib.Harmony("patchcheck.planetfire.holdback").Patch(create,
                postfix: new HarmonyLib.HarmonyMethod(HarmonyLib.AccessTools.DeclaredMethod(typeof(TerraformingReloaded.Patching.PlanetCombustion), "HoldBackPostfix")));
            Console.WriteLine("applied: planet fire hold-back (postfix on GasMixtureHelper.Create(GlobalGasMix, MatterState))");
        }
        catch (Exception e) when (e.ToString().Contains("ECall methods must be packaged"))
        {
            Console.WriteLine("bound:   planet fire hold-back (target found, postfix fits; compiling it needs Unity)");
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED:  planet fire hold-back: " + e.Message);
            failures++;
        }

        // Atmosphere.GetCombustionMultiplierCurved calls Math.Clamp, which this runtime's mscorlib
        // lacks, so the game's own rate cannot run here. Its constants are read off its IL instead,
        // and the check runs with the formula written out in its place; in the game the load-time
        // check runs the shipped rule, which calls the game's method, against the same formula.
        failures += CheckRateConstants();
        string shipped = TerraformingReloaded.Patching.PlanetCombustionCheck.CheckArithmetic(new OfflineRule());
        failures += Judge(shipped == null, "planet fire, Appendix H cases 1 to 20: " + (shipped ?? "gate, rate, products, heat, hold-back, margin, spark, self-sustain, limit, hydrazine, nitrous oxide, liquids, self-test, gathering, armed hold-back, both hold settings, trace hold and the self-test's count all hold"));
        failures += Judge(!TerraformingReloaded.Settings.PlanetAirBurns && !TerraformingReloaded.Settings.PlanetHoldsBackWhileIgnitable && !TerraformingReloaded.Settings.PlanetKeepsTraceGas,
            "the planet's fire, the armed hold-back and the trace hold all ship off");
        Console.WriteLine("info:    the game's hydrazine self-ignition point is "
            + TerraformingReloaded.Patching.PlanetCombustionCheck.HydrazineIgnitionKelvin.ToString("0.###", CultureInfo.InvariantCulture) + " K");

        PrintFireFigures();

        var mutants = new (string What, TerraformingReloaded.Patching.FireRule Rule)[]
        {
            ("a gate on the planet's totals", new GateOnTotals()),
            ("a fixed 573 K ignition point", new FixedIgnition()),
            ("a hold-back of one gas instead of a side", new OneGasHeld()),
            ("a hold-back while not burning", new HeldWhileUnlit()),
            ("fire heat held to the 50 K limit", new FireHeatLimited()),
            ("heat without the heat-capacity term", new NoCapacityTerm()),
            ("liquids written back", new LiquidsBurnt()),
            ("an armed hold-back that ignores the ignition gate", new ArmedWithGateClosed()),
            ("an armed hold-back without the 5 K margin", new ArmedWithoutMargin()),
            ("an armed hold-back that waits for an oxidiser to arrive", new ArmedWaitsForOxidiser()),
        };
        foreach (var mutant in mutants)
        {
            string caught = TerraformingReloaded.Patching.PlanetCombustionCheck.CheckArithmetic(mutant.Rule);
            failures += Judge(caught != null, "planet fire check fails " + mutant.What + (caught != null ? ": " + caught : ""));
        }
        var traceMutants = new (string What, TerraformingReloaded.Patching.TraceHoldRule Rule)[]
        {
            ("a trace test without the exchange rate", new TraceWithoutRate()),
            ("a trace hold that keeps everything", new TraceKeepsAll()),
        };
        foreach (var mutant in traceMutants)
        {
            string caught = TerraformingReloaded.Patching.PlanetCombustionCheck.CheckArithmetic(new OfflineRule(), mutant.Rule);
            failures += Judge(caught != null, "planet fire check fails " + mutant.What + (caught != null ? ": " + caught : ""));
        }
        return failures;
    }

    /// <summary>
    /// The figures docs/PLANET-COMBUSTION.md quotes, worked out by the rule on the game's types and
    /// printed so the document can be checked against them: the rise from oxygen burnt on a Vulcan
    /// of 250,000 cells starting at 1,000 K and warming with its own heat, booked as the game books a burnt cell, and the heat ten sparked
    /// ticks add to Mars. The heat capacity is the tank's alone, as on a world with empty clouds and caps.
    /// </summary>
    private static void PrintFireFigures()
    {
        CultureInfo c = CultureInfo.InvariantCulture;
        foreach (double oxygen in new[] { 5000.0, 3.0e6 })
        {
            Assets.Scripts.GlobalGasMix tank = FireWorld(2.0e9, (Chemistry.GasType.CarbonDioxide, 12.0), (Chemistry.GasType.Methane, 27.0),
                (Chemistry.GasType.Hydrogen, 3.0), (Chemistry.GasType.Pollutant, 15.0));
            tank.Set(new MoleQuantity(oxygen), Chemistry.GasType.Oxygen);
            double c0 = tank.GetHeatCapacity().ToDouble();
            double energy = 0.0, added = 0.0;
            int ticks = 0;
            TerraformingReloaded.Patching.FireTick previous = TerraformingReloaded.Patching.NothingToBurn.Instance;
            var heats = new TerraformingReloaded.Patching.StoredHeats(0.0, 0.0, 0.0);
            while (true)
            {
                double capacity = tank.GetHeatCapacity().ToDouble();
                double kelvin = 1000.0 + heats.External / capacity;
                previous = new OfflineRule().Step(tank, new TerraformingReloaded.Patching.FireConditions(kelvin, kelvin, capacity, false), previous, heats);
                if (!(previous is TerraformingReloaded.Patching.Burning burning))
                {
                    break;
                }
                heats = burning.Heats;
                energy += burning.Burnt.Energy;
                added += burning.Added;
                ticks++;
            }
            double c1 = tank.GetHeatCapacity().ToDouble();
            Console.WriteLine(string.Format(c, "info:    {0:N0} mol of oxygen on a Vulcan of 250,000 cells from 1,000 K: {1} ticks ({2:0.#} s), heat of combustion {3:0.###} GJ, heat capacity {4:0.0} to {5:0.0} MJ/K, stored heat now {6:0.#} K booked as the game books a cell ({7:0.#} K unnetted over the heat capacity after)",
                oxygen, ticks, ticks * 0.5, energy / 1e9, c0 / 1e6, c1 / 1e6, heats.External / c1, energy / c1));
        }
        {
            Assets.Scripts.GlobalGasMix mars = FireWorld(2.0e9, (Chemistry.GasType.CarbonDioxide, 8.66), (Chemistry.GasType.Nitrogen, 0.27),
                (Chemistry.GasType.Oxygen, 0.131), (Chemistry.GasType.Pollutant, 0.058));
            mars.Set(new MoleQuantity(1000.0), Chemistry.GasType.Methane);
            double added = 0.0;
            double capacity = mars.GetHeatCapacity().ToDouble();
            for (int i = 0; i < 10; i++)
            {
                var tick = (TerraformingReloaded.Patching.Burning)new OfflineRule().Step(mars, new TerraformingReloaded.Patching.FireConditions(291.0, 291.0, capacity, true),
                    TerraformingReloaded.Patching.NothingToBurn.Instance, new TerraformingReloaded.Patching.StoredHeats(0.0, 0.0, 0.0));
                added += tick.Added;
            }
            Console.WriteLine(string.Format(c, "info:    Mars with 1,000 mol of methane, sparked for 10 ticks at 291 K: {0:0.#} mol of methane left, {1:0.###} K added ({2:0.0} MJ/K)",
                mars.Get(Chemistry.GasType.Methane).ToDouble(), added / capacity, capacity / 1e6));
        }
    }

    private static Assets.Scripts.GlobalGasMix FireWorld(double litres, params (Chemistry.GasType Type, double PerCell)[] air)
    {
        var tank = new Assets.Scripts.GlobalGasMix(new VolumeLitres(litres));
        foreach (var gas in air)
        {
            tank.Set(new MoleQuantity(gas.PerCell * litres / 8000.0), gas.Type);
        }
        return tank;
    }

    /// <summary>
    /// The game's combustion rate constants, read off Atmosphere.GetCombustionMultiplierCurved's IL:
    /// the formula <see cref="OfflineRule"/> writes out must be the one the game ships.
    /// </summary>
    private static int CheckRateConstants()
    {
        MethodInfo curved = HarmonyLib.AccessTools.DeclaredMethod(typeof(Atmosphere), "GetCombustionMultiplierCurved", Type.EmptyTypes);
        HashSet<double> constants = new HashSet<double>(CecilBody(curved).Where(i => i.Value is double).Select(i => (double)i.Value));
        double[] expected = { 0.1, 0.05, 1.0, 0.002, 1.6, 0.0025, 1.01, 5.0, 0.0 };
        double[] missing = expected.Where(e => !constants.Contains(e)).ToArray();
        return Judge(missing.Length == 0, "the game's combustion rate still uses the constants the planet fire's offline check writes out"
            + (missing.Length > 0 ? "; missing " + string.Join(", ", missing.Select(m => m.ToString("R", CultureInfo.InvariantCulture))) : ""));
    }

    /// <summary>
    /// The shipped rule with the game's rate written out (docs/PLANET-COMBUSTION.md, Decisions): the
    /// curve on the temperature plus 273.15, its nitrous oxide or ozone branch above a tenth of the
    /// oxidiser, and all of it when either side is under the game's 0.0003 mol.
    /// </summary>
    private class OfflineRule : TerraformingReloaded.Patching.FireRule
    {
        public override double Rate(GasMixture sample)
        {
            double least = AtmosphereHelper.MinimumMolesForProcessing.ToDouble();
            double fuel = sample.TotalFuel.ToDouble();
            double oxidiser = sample.TotalOxidiser.ToDouble();
            if ((fuel < least || oxidiser < least) && sample.TotalHypergolics.ToDouble() < least)
            {
                return 1.0;
            }
            double nitrous = (sample.NitrousOxide.Quantity + sample.LiquidNitrousOxide.Quantity).ToDouble() / oxidiser;
            double ozone = (sample.Ozone.Quantity + sample.LiquidOzone.Quantity).ToDouble() / oxidiser;
            double kelvin = sample.Temperature.ToDouble() + 273.15;
            double share = nitrous > 0.1 || ozone > 0.1
                ? 0.05 + 1.0 / Math.Pow(0.0025 * kelvin, 1.01)
                : 0.05 + 1.0 / Math.Pow(0.002 * kelvin, 1.6);
            return Math.Max(0.0, Math.Min(1.0, share)) / 5.0;
        }
    }

    private sealed class GateOnTotals : OfflineRule
    {
        public override GasMixture Sample(Assets.Scripts.GlobalGasMix tank, double kelvin) => Copy(tank, 1.0, kelvin);
    }

    private sealed class FixedIgnition : OfflineRule
    {
        public override bool LitByHeat(GasMixture sample) => sample.Temperature.ToDouble() > 573.15;
    }

    private sealed class OneGasHeld : OfflineRule
    {
        public override TerraformingReloaded.Patching.HeldGases ScarceSide(GasMixture sample)
        {
            TerraformingReloaded.Patching.HeldGases side = base.ScarceSide(sample);
            foreach (Chemistry.GasType type in TerraformingReloaded.Patching.FireGases.Burnable)
            {
                if (side.Contains(type) && sample.GetMoleValue(type).Quantity.ToDouble() > 0.0)
                {
                    return TerraformingReloaded.Patching.HeldGases.Of(new[] { type });
                }
            }
            return side;
        }
    }

    private sealed class HeldWhileUnlit : OfflineRule
    {
        public override TerraformingReloaded.Patching.HeldGases HeldBack(TerraformingReloaded.Patching.FireTick tick)
            => tick is TerraformingReloaded.Patching.Unlit unlit ? unlit.Scarce : base.HeldBack(tick);
    }

    private sealed class FireHeatLimited : OfflineRule
    {
        public override TerraformingReloaded.Patching.StoredHeats Settle(TerraformingReloaded.Patching.StoredHeats heats, double capacity, double? halfLifeMinutes, double limitKelvin, double tickSeconds)
        {
            TerraformingReloaded.Patching.StoredHeats settled = base.Settle(new TerraformingReloaded.Patching.StoredHeats(heats.Latent, heats.External, 0.0), capacity, halfLifeMinutes, limitKelvin, tickSeconds);
            return new TerraformingReloaded.Patching.StoredHeats(settled.Latent, settled.External, Math.Min(heats.Combustion, settled.External));
        }
    }

    private sealed class NoCapacityTerm : OfflineRule
    {
        public override double NetHeat(TerraformingReloaded.Patching.Burnt burnt, double kelvin) => burnt.Energy;
    }

    /// <summary>The whole tank, liquids too, through the game's burn and written back.</summary>
    private sealed class LiquidsBurnt : OfflineRule
    {
        public override TerraformingReloaded.Patching.Burnt Burn(Assets.Scripts.GlobalGasMix tank, double rate, double kelvin)
        {
            var types = ((Chemistry.GasType[])Enum.GetValues(typeof(Chemistry.GasType)))
                .Where(t => t != Chemistry.GasType.Undefined && Mole.MatterState(t) != AtmosphereHelper.MatterState.None).ToArray();
            GasMixture whole = GasMixtureHelper.Create();
            foreach (Chemistry.GasType type in types)
            {
                whole.SetMoleValue(type, tank.Get(type), MoleEnergy.Zero);
            }
            whole.TotalEnergy = new MoleEnergy(whole.HeatCapacity, new TemperatureKelvin(kelvin));
            double capacity = tank.GetHeatCapacity().ToDouble();
            double energy = whole.Combust(rate, out _, out _).ToDouble();
            foreach (Chemistry.GasType type in types)
            {
                tank.Set(whole.GetMoleValue(type).Quantity, type);
            }
            return new TerraformingReloaded.Patching.Burnt(energy, tank.GetHeatCapacity().ToDouble() - capacity, 0.0, 0.0, 0.0);
        }
    }

    private sealed class ArmedWithGateClosed : OfflineRule
    {
        public override TerraformingReloaded.Patching.HeldGases Armed(Assets.Scripts.GlobalGasMix tank, double peakKelvin) => SideToHold(Sample(tank, peakKelvin));
    }

    private sealed class ArmedWithoutMargin : OfflineRule
    {
        public override TerraformingReloaded.Patching.HeldGases Armed(Assets.Scripts.GlobalGasMix tank, double peakKelvin)
        {
            GasMixture gate = Sample(tank, peakKelvin);
            return LitByHeat(gate) ? SideToHold(gate) : TerraformingReloaded.Patching.HeldGases.None;
        }
    }

    private sealed class ArmedWaitsForOxidiser : OfflineRule
    {
        public override TerraformingReloaded.Patching.HeldGases SideToHold(GasMixture sample) => ScarceSide(sample);
    }

    private sealed class TraceWithoutRate : TerraformingReloaded.Patching.TraceHoldRule
    {
        public override bool Deleted(double share, double exchangeRate) => share < Chemistry.MINIMUM_QUANTITY_MOLES.ToDouble();
    }

    private sealed class TraceKeepsAll : TerraformingReloaded.Patching.TraceHoldRule
    {
        public override bool Deleted(double share, double exchangeRate) => true;
    }

    /// <summary>
    /// A comet's rules (docs/COMET.md sections 2, 3, 5 and 8) by their own check, then wrong rules the
    /// check must catch; its reactions by worked cases; and the darker sky's two postfixes bound to
    /// their targets, which need Unity to compile.
    /// </summary>
    private static int CheckComets()
    {
        int failures = 0;
        string rules = TerraformingReloaded.Comets.CometRules.Check(TerraformingReloaded.Comets.CometRules.Shipped);
        failures += Judge(rules == null, "comet rules: " + (rules ?? "the safe distance at the falling rocks' reach and outside the drawn fireball and ground zero, a fireball seen over the drawn horizon, a console comet's range held to both and a preview's as asked, the wave, the push bands, the loudness and the darker sky hold docs/COMET.md's tables"));
        var wrongRules = new (string What, TerraformingReloaded.Comets.CometRules Rules)[]
        {
            ("a wave that falls with the distance rather than its square", new LinearWave()),
            ("a wave that goes on growing past a billion moles", new UncappedWave()),
            ("a safe distance 500 m short", new ShortSafeDistance()),
            ("a safe distance with the 0.16 floor of 1,500 m plus 500 m a step of scale, out of sight for small comets", new LogScaleSafeDistance()),
            ("a safe distance at the drawn fireball's edge, with no margin past its boils", new BareFireballSafeDistance()),
            ("a safe distance inside the falling rocks, past the fireball and ground zero alone", new InsideTheRocks()),
            ("a range= past where the fireball is seen honoured as asked", new PastSightHonoured()),
            ("a preview held to the safe distance", new PreviewHeldClear()),
            ("a fireball seen from the ground, not from a standing player's eye", new EyelessSight()),
            ("a sound as loud wherever the listener is", new FlatLoudness()),
            ("a darker sky as deep as the 0.16 log scale made it", new LogScaleSky()),
            ("a hard push past the game's 20 m/s", new OverspeedPush()),
            ("suit damage that can knock a player out", new KnockoutPush()),
            ("a gentle push with no upward part", new FlatPush()),
            ("a sky that never clears", new StuckSky()),
        };
        foreach (var wrong in wrongRules)
        {
            string caught = TerraformingReloaded.Comets.CometRules.Check(wrong.Rules);
            failures += Judge(caught != null, "comet rules check fails " + wrong.What + (caught != null ? ": " + caught : ""));
        }
        string yieldCheck = TerraformingReloaded.Comets.CometYield.Check(TerraformingReloaded.Comets.CometYield.Shipped);
        failures += Judge(yieldCheck == null, "comet yield: " + (yieldCheck ?? string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "the wave refitted to the blast curve gives {0:0.####E+0} kt a mole, the laws hold against their sources, the fireball is never drawn inside its damage zone, the cloud stays inside the far clip",
            TerraformingReloaded.Comets.CometYield.FitKilotonsPerMole(TerraformingReloaded.Comets.CometRules.Shipped))));
        var wrongYields = new (string What, TerraformingReloaded.Comets.CometYield Yield)[]
        {
            ("a yield growing as the 2/3 power of the moles", new TwoThirdsYield()),
            ("a yield growing with the logarithm of the moles", new LogYield()),
            ("a yield a fifth too big", new BigYield()),
            ("a fireball drawn by the law alone, smaller than its damage zone", new FireballInsideZone()),
            ("a fireball growing as the cube root of the yield", new CubeRootFireball()),
            ("a cloud rising as the cube root of the yield", new CubeRootCloud()),
            ("a far clip of four times the impact's distance, as 0.16 had", new ShortFarClip()),
            ("a show that outlasts the darker sky", new LongShow()),
        };
        foreach (var wrong in wrongYields)
        {
            string caught = TerraformingReloaded.Comets.CometYield.Check(wrong.Yield);
            failures += Judge(caught != null, "comet yield check fails " + wrong.What + (caught != null ? ": " + caught : ""));
        }
        Console.WriteLine("billow:  " + TerraformingReloaded.Comets.CometBillow.Measure(TerraformingReloaded.Comets.CometBillow.Shipped));
        Console.WriteLine("flame:   " + TerraformingReloaded.Comets.CometFlame.Measure(TerraformingReloaded.Comets.CometFlame.Shipped));
        Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "fire:    drawn out to {0:0.###} of the fireball's radius, its farthest layer to {1:0.###}; the heat zone is the radius",
            TerraformingReloaded.Comets.CometLook.Shipped.FireExtent(TerraformingReloaded.Comets.CometFlame.Measure(TerraformingReloaded.Comets.CometFlame.Shipped).Outer),
            TerraformingReloaded.Comets.CometLook.ShippedDrawnFireballShare));
        string lookCheck = TerraformingReloaded.Comets.CometLook.Check(TerraformingReloaded.Comets.CometLook.Shipped);
        failures += Judge(lookCheck == null, "comet look: " + (lookCheck ?? "the flash whites out the view for at most 0.3 s from anywhere, every layer of the cloud fits the part it draws and keeps its proportions at every size, the layers fit under the particle cap, the cloud's puff is a soft mass lit from above whose frames run on into each other, puffs are thin enough to blend where they cross, the fireball's flame is fire hottest at its heart with an edge broken into tongues, drawn out to the heat zone and no farther, and its fire bounded in what it draws, the cloud stands until the last 30 s of the show, and its stem and cap are fed in full and never past their limits"));
        var wrongLooks = new (string What, TerraformingReloaded.Comets.CometLook Look)[]
        {
            ("a flash that fades over a second", new LingeringFlash()),
            ("a thermal pulse that holds the view white", new WhiteThermal()),
            ("stem puffs half as wide again as the stem", new WideStemPuffs()),
            ("a surge whose puffs may fill the screen", new FullScreenSurge()),
            ("cap puffs drawn from the fireball rather than the cap", new CapFromFireball()),
            ("cloud puffs as opaque as 0.16's", new OpaquePuffs()),
            ("a puff cut out as a disc with a hard edge", new PuffOf(new HardPuff())),
            ("a puff full to its rim, with nothing eaten from its edge", new PuffOf(new FullPuff())),
            ("a puff lit from below", new PuffOf(new PuffLitFromBelow())),
            ("a puff whose frames jump where they wrap", new PuffOf(new PuffJumpsAtWrap())),
            ("a cloud that fades over the show's last 90 s", new EarlyClearing()),
            ("a stem and a cap fed past their limits, as 0.22.2 fed them", new OverFed()),
            ("a cloud fed at half of what its limits hold", new UnderFed()),
            ("a cap opened with half its limit at once", new HalfOpened()),
            ("the 0.22 fireball: a disc darker toward its rim, cut out with a hard edge", new FlameOf(new BallFace())),
            ("a flame that is a round glow, with nothing broken from its edge", new FlameOf(new RoundGlow())),
            ("a flame with no tongues and nothing eaten from its edge", new FlameOf(new NoTongues())),
            ("a flame one heat throughout", new FlameOf(new FlatFlame())),
            ("a flame hotter at its rim than its heart, as a lit ball", new FlameOf(new HotRimFlame())),
            ("a flame cut out with a hard edge", new FlameOf(new HardFlame())),
            ("a flame whose frames jump where they wrap", new FlameOf(new FlameJumpsAtWrap())),
            ("fire drawn past the heat zone, as 0.22's boils reached 1.18 of it", new FireBeyondHeat()),
            ("fire drawn as a ball well inside the heat zone", new FireInsideHeat()),
            ("fire fed on after it has cooled to smoke", new FireFedCold()),
            ("fire drawn with three times the flames", new CrowdedFire()),
        };
        foreach (var wrong in wrongLooks)
        {
            string caught = TerraformingReloaded.Comets.CometLook.Check(wrong.Look);
            failures += Judge(caught != null, "comet look check fails " + wrong.What + (caught != null ? ": " + caught : ""));
        }
        foreach (double moles in new[] { 1e5, 1e7, 1e9 })
        {
            var sizes = TerraformingReloaded.Comets.CometYield.Shipped.For(moles, TerraformingReloaded.Comets.CelestialTuning.Defaults);
            Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "layers:  {0:0.#E+0} mol: {1}",
                moles, string.Join("; ", TerraformingReloaded.Comets.CometLook.Shipped.Layers(sizes))));
        }
        foreach (double moles in new[] { 1e5, 1e6, 1e7, 3.6e7, 1e8, 1e9 })
        {
            var shipped = TerraformingReloaded.Comets.CometRules.Shipped;
            var sizes = TerraformingReloaded.Comets.CometYield.Shipped.For(moles, TerraformingReloaded.Comets.CelestialTuning.Defaults);
            double safe = shipped.SafeDistance(moles, TerraformingReloaded.Comets.CelestialTuning.Defaults);
            double far = TerraformingReloaded.Comets.CometYield.Shipped.FarClipMetres(safe, 0.001 * Math.Pow((safe - 144.0) * 0.3, 2.0), sizes);
            Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "table:   {0:0.#E+0} mol: {1}; far clip {2:N0} m from the safe distance, {3:N0} m",
                moles, sizes, far, safe));
        }
        string zoneCheck = TerraformingReloaded.Comets.CometZones.Check(TerraformingReloaded.Comets.CometZones.Shipped);
        failures += Judge(zoneCheck == null, "comet zones: " + (zoneCheck ?? "ground zero, the fireball's heat as far as it is drawn and the falling rocks nest in one table; the heat is the game's lava rate for the fireball's growth, inside it only; a rock is the game's suit-burst explosion, one to a square, by its chance as an ejecta blanket thins, nearest first up to the cap, never outside the falling rocks and never before the wave"));
        var wrongZones = new (string What, TerraformingReloaded.Comets.CometZones Zones)[]
        {
            ("a fireball's heat at 2.24 times ground zero, smaller than the fireball drawn", new GroundZeroHeat()),
            ("zones judged outermost first", new OutermostZone()),
            ("a fireball's heat that falls off toward its edge", new FadingHeat()),
            ("a fireball's heat for the thermal pulse's peak alone", new PeakHeat()),
            ("a fireball that burns past its own edge", new HeatPastTheFireball()),
            ("rocks past the cap", new UncappedRocks()),
            ("rocks over the whole wave, past the falling rocks", new RocksEverywhere()),
            ("a chance of a rock the same everywhere in the falling rocks", new EvenRocks()),
            ("rocks the farthest first", new FarthestRocks()),
            ("rocks that come down before the wave gets there", new EarlyRocks()),
        };
        foreach (var wrong in wrongZones)
        {
            string caught = TerraformingReloaded.Comets.CometZones.Check(wrong.Zones);
            failures += Judge(caught != null, "comet zones check fails " + wrong.What + (caught != null ? ": " + caught : ""));
        }
        foreach (double moles in new[] { 1e5, 1e6, 1e7, 1.524e7, 1e8, 1e9 })
        {
            var shipped = TerraformingReloaded.Comets.CometRules.Shipped;
            var tuning = TerraformingReloaded.Comets.CelestialTuning.Defaults;
            var reach = TerraformingReloaded.Comets.CometZones.Shipped.ReachFor(moles, tuning);
            var sizes = TerraformingReloaded.Comets.CometYield.Shipped.For(moles, tuning);
            double safe = shipped.SafeDistance(moles, tuning);
            Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "zones:   {0:0.###E+0} mol: {1}; burn {2:0.#} in the fireball; a rock certain at {3:N0} m, {4:0.###} at {5:N0} m; safe distance {6:N0} m, {7:0.#} kPa there; sound {8:0.##} there; sky {9:0.###} dimmer",
                moles, reach, TerraformingReloaded.Comets.CometZones.Shipped.HeatBurn(0.5 * (reach.GroundZero + reach.Heat), reach, sizes), reach.Inner,
                TerraformingReloaded.Comets.CometZones.Shipped.RockChance(reach.Debris, reach), reach.Debris, safe, shipped.PeakKPa(moles, safe),
                shipped.Loudness(shipped.PeakKPa(moles, safe)), shipped.SkyDepth(moles)));
        }
        string ground = TerraformingReloaded.Comets.CometGround.Check(TerraformingReloaded.Comets.CometGround.Shipped);
        failures += Judge(ground == null, "comet ground: " + (ground ?? "the impact's height from the voxels, the world's edge outside them, and the curved ground's drop as measured on Mars"));
        var wrongGround = new (string What, TerraformingReloaded.Comets.CometGround Ground)[]
        {
            ("a column read only every 8 m", new StridedGround()),
            ("the ground at the bottom of its top voxel", new GroundOneLow()),
            ("the lowest ground in a column rather than the highest", new LowestGround()),
            ("a point outside the voxel world read where it is", new UnclampedGround()),
            ("a drop that starts at the viewer", new DropFromViewer()),
            ("a drop that grows with the distance rather than its square", new LinearDrop()),
            ("a drop that leaves out the orbital view's lift", new DropWithoutLift()),
            ("a drop taken from the point's place before recentring", new DropNotRecentred()),
        };
        foreach (var wrong in wrongGround)
        {
            string caught = TerraformingReloaded.Comets.CometGround.Check(wrong.Ground);
            failures += Judge(caught != null, "comet ground check fails " + wrong.What + (caught != null ? ": " + caught : ""));
        }
        string viewpoint = TerraformingReloaded.Comets.CometViewpoint.Check(TerraformingReloaded.Comets.CometViewpoint.Shipped);
        failures += Judge(viewpoint == null, "comet viewpoint: " + (viewpoint ?? "a console comet is aimed from the player who ran it, a dedicated server's first player online and never its undrawn scene camera, the rig's camera, a played game's own view"));
        var wrongViewpoints = new (string What, TerraformingReloaded.Comets.CometViewpoint Rule)[]
        {
            ("the camera first wherever there is one, as 0.22.0 had it", new CameraFirstViewpoint()),
            ("the first player online before the one who ran the command", new OnlineBeforeInvoker()),
            ("a dedicated server's undrawn camera with nobody online", new UndrawnCameraViewpoint()),
            ("the rig's drawn camera passed over for the world origin", new NoRigCamera()),
            ("a hosting game's own view before the joined player who ran the command", new HostBeforeInvoker()),
        };
        foreach (var wrong in wrongViewpoints)
        {
            string caught = TerraformingReloaded.Comets.CometViewpoint.Check(wrong.Rule);
            failures += Judge(caught != null, "comet viewpoint check fails " + wrong.What + (caught != null ? ": " + caught : ""));
        }
        try
        {
            TerraformingReloaded.Comets.CometInvoker.Apply(new HarmonyLib.Harmony("patchcheck.comet.invoking.player"));
            Console.WriteLine("applied: comet invoking player");
        }
        catch (Exception e) when (e.ToString().Contains("ECall methods must be packaged"))
        {
            Console.WriteLine("bound:   comet invoking player (the serverrun message and the client it names found; compiling it needs Unity)");
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED:  comet invoking player: " + e.Message);
            failures++;
        }
        failures += CheckVoices();
        string reactions = TerraformingReloaded.Comets.CometReactions.Check();
        failures += Judge(reactions == null, "comet reactions: " + (reactions ?? "steam, burning, dry ice, toxic and ionised each as strong as their share, fuel burning only with an oxidiser"));
        try
        {
            TerraformingReloaded.Patching.CometSky.Apply(new HarmonyLib.Harmony("patchcheck.cometsky"));
            Console.WriteLine("applied: comet sky");
        }
        catch (Exception e) when (e.ToString().Contains("ECall methods must be packaged"))
        {
            Console.WriteLine("bound:   comet sky (both targets found, every value it scales is there; compiling it needs Unity)");
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED:  comet sky: " + e.Message);
            failures++;
        }
        return failures;
    }

    /// <summary>
    /// The sounds a show starts and has to end (0.25.1), by the rule's own check on a made-up pool, then wrong
    /// rules the check must catch. That a show lets go of the camera and the sky before the next one is built is
    /// read from its code: End gives everything back first and only then hands the object to Unity.
    /// </summary>
    private static int CheckVoices()
    {
        int failures = 0;
        string voices = TerraformingReloaded.Comets.CometVoicesCheck.Check((plays, stop) => new Voices(plays, stop));
        failures += Judge(voices == null, "comet sounds: " + (voices ?? "every sound a show started ends with it, the looping gust too, and a source the game uses again is left alone"));
        var wrongVoices = new (string Name, Func<Func<Source, int, bool>, Action<Source, int>, Voices> Make)[]
        {
            ("a gust nobody keeps, as in 0.25.0", (plays, stop) => new GustForgotten(plays, stop)),
            ("a source stopped whatever it plays by now, as in 0.25.0", (plays, stop) => new Voices((source, clips) => source.Clips != 0, stop)),
            ("finished sounds never let go", (plays, stop) => new NeverLetsGo(plays, stop)),
            ("one source held twice", (plays, stop) => new HeldTwice(plays, stop)),
            ("one sound's end ending all", (plays, stop) => new EndsAll(plays, stop)),
            ("sounds still held after the end", (plays, stop) => new HeldAfterEnd(plays, stop)),
        };
        foreach (var wrong in wrongVoices)
        {
            string caught = TerraformingReloaded.Comets.CometVoicesCheck.Check(wrong.Make);
            failures += Judge(caught != null, "comet sounds check fails " + wrong.Name + (caught == null ? ": it passes" : ": " + caught));
        }

        Assembly comets = typeof(TerraformingReloaded.Comets.CometVoicesCheck).Assembly;
        Type show = comets.GetType("TerraformingReloaded.Comets.CometShow", true);
        List<string> end = CecilCallNames(show.GetMethod("End"));
        int release = end.IndexOf("CometShow.Release");
        int destroy = end.IndexOf("Object.Destroy");
        failures += Judge(release >= 0 && destroy > release, "a comet show gives back its sounds, the camera and the sky before its object is destroyed: " + string.Join(", ", end));
        List<string> give = CecilCallNames(show.GetMethod("Release", BindingFlags.Instance | BindingFlags.NonPublic));
        failures += Judge(give.Contains("CometSound.Stop") && give.Contains("CometShow.RestoreCamera"), "what a comet show gives back is its sounds and the camera with the sky");
        foreach (string way in new[] { "Play", "Update", "Step" })
        {
            List<string> calls = CecilCallNames(show.GetMethod(way, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
            failures += Judge(calls.Contains("CometShow.End") && !calls.Contains("Object.Destroy"), "a comet show that ends in " + way + " ends through End");
        }
        List<string> director = CecilCallNames(comets.GetType("TerraformingReloaded.Comets.CometDirector", true).GetMethod("EndShow", BindingFlags.Instance | BindingFlags.NonPublic));
        failures += Judge(director.Contains("CometShow.End") && !director.Contains("Object.Destroy"), "a comet show called off or replaced ends through End");
        return failures;
    }

    private class Voices : TerraformingReloaded.Comets.CometVoices<Source>
    {
        public Voices(Func<Source, int, bool> plays, Action<Source, int> stop) : base(plays, stop)
        {
        }
    }

    private sealed class GustForgotten : Voices
    {
        public GustForgotten(Func<Source, int, bool> plays, Action<Source, int> stop) : base(plays, stop)
        {
        }

        public override Source Own(Source source, int clips) => clips == TerraformingReloaded.Comets.CometVoicesCheck.Gust ? source : base.Own(source, clips);
    }

    private sealed class NeverLetsGo : Voices
    {
        public NeverLetsGo(Func<Source, int, bool> plays, Action<Source, int> stop) : base(plays, stop)
        {
        }

        public override void LetGoOfFinished()
        {
        }
    }

    private sealed class HeldTwice : Voices
    {
        public HeldTwice(Func<Source, int, bool> plays, Action<Source, int> stop) : base(plays, stop)
        {
        }

        public override Source Own(Source source, int clips)
        {
            LetGoOfFinished();
            if (source != null)
            {
                Held.Add(new Voice(source, clips));
            }
            return source;
        }
    }

    private sealed class EndsAll : Voices
    {
        public EndsAll(Func<Source, int, bool> plays, Action<Source, int> stop) : base(plays, stop)
        {
        }

        public override void End(Source source, int clips) => EndAll();
    }

    private sealed class HeldAfterEnd : Voices
    {
        public HeldAfterEnd(Func<Source, int, bool> plays, Action<Source, int> stop) : base(plays, stop)
        {
        }

        public override void EndAll()
        {
            List<Voice> held = new List<Voice>(Held);
            base.EndAll();
            Held.AddRange(held);
        }
    }

    /// <summary>
    /// The comets on the space map: the save, the map icon and the site guard go in, or bind where
    /// compiling the patched method needs Unity. Their rules are CheckCelestial's.
    /// </summary>
    private static int CheckCometMap()
    {
        int failures = 0;
        string save = TerraformingReloaded.Comets.CometMap.CheckSave();
        failures += Judge(save == null, "comet map save: " + (save ?? "comets waiting, in flight and stranded read back from the save to the last bit, a flight stands where it was saved whenever its load puts it back on the clock, every node a comet refers to moves to the id the load gives it, and a comet falling at the save lands at the same clock time after its load"));
        failures += Judge(!TerraformingReloaded.Comets.CometMap.NothingToStep(0, 1) && !TerraformingReloaded.Comets.CometMap.NothingToStep(1, 0)
            && !TerraformingReloaded.Comets.CometMap.NothingToStep(1, 1) && TerraformingReloaded.Comets.CometMap.NothingToStep(0, 0),
            "the only comet, falling and so off the map, is still stepped, so its fall goes back on the clock when comets are switched on again");
        var parts = new (string Name, Action<HarmonyLib.Harmony> Apply)[]
        {
            ("comet map save", TerraformingReloaded.Comets.CometMapPatches.ApplySave),
            ("comet map icon", TerraformingReloaded.Comets.CometMapIcons.Apply),
            ("comet site guard", TerraformingReloaded.Comets.CometMapPatches.ApplyGuard),
            ("comet rocket actions", TerraformingReloaded.Comets.CometActionPatches.Apply),
            ("comet action buttons", TerraformingReloaded.Comets.CometActionPatches.ApplyButtons),
        };
        foreach (var part in parts)
        {
            try
            {
                part.Apply(new HarmonyLib.Harmony("patchcheck." + part.Name.Replace(' ', '.')));
                Console.WriteLine("applied: " + part.Name);
            }
            catch (Exception e) when (e.ToString().Contains("ECall methods must be packaged"))
            {
                Console.WriteLine("bound:   " + part.Name + " (targets found, patch bodies fit; compiling one needs Unity)");
            }
            catch (Exception e)
            {
                Console.WriteLine("FAILED:  " + part.Name + ": " + e.Message);
                failures++;
            }
        }
        return failures;
    }

    /// <summary>The camera, wherever there is one, before anyone: what a dedicated server did before 0.22.1.</summary>
    private sealed class CameraFirstViewpoint : TerraformingReloaded.Comets.CometViewpoint
    {
        public override TerraformingReloaded.Comets.ViewSource Choose(TerraformingReloaded.Comets.ViewFacts f) =>
            f.HasCamera ? TerraformingReloaded.Comets.ViewSource.Camera : base.Choose(f);
    }

    private sealed class OnlineBeforeInvoker : TerraformingReloaded.Comets.CometViewpoint
    {
        public override TerraformingReloaded.Comets.ViewSource Choose(TerraformingReloaded.Comets.ViewFacts f) =>
            f.BatchMode && f.HasOnlinePlayer ? TerraformingReloaded.Comets.ViewSource.OnlinePlayer : base.Choose(f);
    }

    private sealed class UndrawnCameraViewpoint : TerraformingReloaded.Comets.CometViewpoint
    {
        public override TerraformingReloaded.Comets.ViewSource Choose(TerraformingReloaded.Comets.ViewFacts f) =>
            f.BatchMode && !f.HasInvoker && !f.HasOnlinePlayer && f.HasCamera ? TerraformingReloaded.Comets.ViewSource.Camera : base.Choose(f);
    }

    private sealed class NoRigCamera : TerraformingReloaded.Comets.CometViewpoint
    {
        public override TerraformingReloaded.Comets.ViewSource Choose(TerraformingReloaded.Comets.ViewFacts f)
        {
            TerraformingReloaded.Comets.ViewSource chosen = base.Choose(f);
            return f.BatchMode && chosen == TerraformingReloaded.Comets.ViewSource.Camera ? TerraformingReloaded.Comets.ViewSource.WorldOrigin : chosen;
        }
    }

    private sealed class HostBeforeInvoker : TerraformingReloaded.Comets.CometViewpoint
    {
        public override TerraformingReloaded.Comets.ViewSource Choose(TerraformingReloaded.Comets.ViewFacts f) =>
            !f.BatchMode && f.HasCamera ? TerraformingReloaded.Comets.ViewSource.Camera : base.Choose(f);
    }

    private sealed class StridedGround : TerraformingReloaded.Comets.CometGround
    {
        public override double? Surface(Func<int, double> density, int top)
        {
            for (int y = top; y >= 0; y -= Stride)
            {
                if (density(y) >= SolidDensity)
                {
                    return y + 1;
                }
            }
            return null;
        }
    }

    private sealed class GroundOneLow : TerraformingReloaded.Comets.CometGround
    {
        public override double? Surface(Func<int, double> density, int top) => base.Surface(density, top) - 1.0;
    }

    private sealed class LowestGround : TerraformingReloaded.Comets.CometGround
    {
        public override double? Surface(Func<int, double> density, int top)
        {
            for (int y = 0; y <= top; y++)
            {
                if (density(y) < SolidDensity)
                {
                    return y == 0 ? (double?)null : y;
                }
            }
            return top + 1;
        }
    }

    private sealed class UnclampedGround : TerraformingReloaded.Comets.CometGround
    {
        public override Column ColumnFor(double x, double z, int halfWidth) => new Column(x, z, base.ColumnFor(x, z, halfWidth).Inside);
    }

    private sealed class DropFromViewer : TerraformingReloaded.Comets.CometGround
    {
        public override double Drop(double metres, Curve curve) =>
            base.Drop(metres + curve.Start, curve);
    }

    private sealed class LinearDrop : TerraformingReloaded.Comets.CometGround
    {
        public override double Drop(double metres, Curve curve) =>
            Math.Max(0.0, metres - curve.Start) * curve.Amount * 0.6 - curve.Lift;
    }

    private sealed class DropWithoutLift : TerraformingReloaded.Comets.CometGround
    {
        public override double Drop(double metres, Curve curve) => base.Drop(metres, curve) + curve.Lift;
    }

    private sealed class DropNotRecentred : TerraformingReloaded.Comets.CometGround
    {
        public override double DropAt(double x, double z, double viewerX, double viewerZ, Curve curve) =>
            Drop(Math.Sqrt((x - viewerX) * (x - viewerX) + (z - viewerZ) * (z - viewerZ)), curve);
    }

    private sealed class LinearWave : TerraformingReloaded.Comets.CometRules
    {
        public override double PeakKPa(double moles, double metres) => base.PeakKPa(moles, metres) * Math.Max(100.0, metres) / ReferenceMetres;
    }

    private sealed class UncappedWave : TerraformingReloaded.Comets.CometRules
    {
        public override double PeakKPa(double moles, double metres)
        {
            double ratio = ReferenceMetres / Math.Max(NearestMetres, metres);
            return ReferencePeakKPa * Math.Pow(moles / ReferenceMoles, 2.0 / 3.0) * ratio * ratio;
        }
    }

    private sealed class ShortSafeDistance : TerraformingReloaded.Comets.CometRules
    {
        public override double SafeDistance(double moles, TerraformingReloaded.Comets.CelestialTuning tuning) => base.SafeDistance(moles, tuning) - 500.0;
    }

    private sealed class LogScaleSafeDistance : TerraformingReloaded.Comets.CometRules
    {
        public override double SafeDistance(double moles, TerraformingReloaded.Comets.CelestialTuning tuning) =>
            Math.Max(1500.0 + 500.0 * Scale(moles), base.SafeDistance(moles, tuning));
    }

    private sealed class BareFireballSafeDistance : TerraformingReloaded.Comets.CometRules
    {
        public override double SafeDistance(double moles, TerraformingReloaded.Comets.CelestialTuning tuning)
        {
            double fireball = TerraformingReloaded.Comets.CometYield.Shipped.For(moles, tuning).FireballMetres;
            double groundZero = TerraformingReloaded.Comets.CelestialRules.Shipped.GroundZeroMetres(moles, tuning.GroundZeroMetresAt1e6);
            return Math.Max(RocksReachMetres(moles, tuning), Math.Max(fireball, groundZero));
        }
    }

    private sealed class InsideTheRocks : TerraformingReloaded.Comets.CometRules
    {
        public override double SafeDistance(double moles, TerraformingReloaded.Comets.CelestialTuning tuning)
        {
            double fireball = TerraformingReloaded.Comets.CometYield.Shipped.For(moles, tuning).FireballMetres;
            double groundZero = TerraformingReloaded.Comets.CelestialRules.Shipped.GroundZeroMetres(moles, tuning.GroundZeroMetresAt1e6);
            return SafeFireballMargin * Math.Max(fireball, groundZero);
        }
    }

    private sealed class PastSightHonoured : TerraformingReloaded.Comets.CometRules
    {
        public override ConsoleRange RangeFor(double? asked, bool preview, double safe, double seen) =>
            asked.HasValue && asked.Value > seen && !preview ? new ConsoleRange(Math.Max(asked.Value, safe), true, RangeNote.None) : base.RangeFor(asked, preview, safe, seen);
    }

    private sealed class PreviewHeldClear : TerraformingReloaded.Comets.CometRules
    {
        public override ConsoleRange RangeFor(double? asked, bool preview, double safe, double seen) => base.RangeFor(asked, false, safe, seen);
    }

    private sealed class EyelessSight : TerraformingReloaded.Comets.CometRules
    {
        public override double SeenMetres(double heightMetres, double curvature) =>
            curvature > 0.0 ? TerraformingReloaded.Comets.CometGround.CurveStartMetres + Math.Sqrt(Math.Max(0.0, heightMetres) / (0.001 * curvature * curvature)) : double.PositiveInfinity;
    }

    private sealed class FlatLoudness : TerraformingReloaded.Comets.CometRules
    {
        public override double Loudness(double peakKPa) => 0.85;
    }

    private sealed class LogScaleSky : TerraformingReloaded.Comets.CometRules
    {
        public override double SkyDepth(double moles) => SkyDimSmallest + (SkyDimLargest - SkyDimSmallest) * Math.Max(0.0, Math.Min(1.0, (Scale(moles) - 1.0) / 2.0));
    }

    private sealed class GroundZeroHeat : TerraformingReloaded.Comets.CometZones
    {
        public override TerraformingReloaded.Comets.ZoneReach ReachFor(double moles, TerraformingReloaded.Comets.CelestialTuning tuning)
        {
            var reach = base.ReachFor(moles, tuning);
            return new TerraformingReloaded.Comets.ZoneReach(reach.GroundZero, 2.24 * reach.GroundZero, reach.Debris);
        }
    }

    private sealed class OutermostZone : TerraformingReloaded.Comets.CometZones
    {
        public override TerraformingReloaded.Comets.CometZone ZoneAt(double metres, TerraformingReloaded.Comets.ZoneReach reach)
        {
            if (metres <= reach.Debris)
            {
                return TerraformingReloaded.Comets.CometZone.Debris;
            }
            return TerraformingReloaded.Comets.CometZone.Wave;
        }
    }

    private sealed class FadingHeat : TerraformingReloaded.Comets.CometZones
    {
        public override double HeatBurn(double metres, TerraformingReloaded.Comets.ZoneReach reach, TerraformingReloaded.Comets.CometSizes sizes) =>
            base.HeatBurn(metres, reach, sizes) * Math.Max(0.0, 1.0 - metres / Math.Max(1.0, reach.Heat));
    }

    private sealed class PeakHeat : TerraformingReloaded.Comets.CometZones
    {
        public override double HeatBurn(double metres, TerraformingReloaded.Comets.ZoneReach reach, TerraformingReloaded.Comets.CometSizes sizes) =>
            base.HeatBurn(metres, reach, sizes) * sizes.FlashPeakSeconds / Math.Max(1e-9, sizes.FireballSeconds);
    }

    private sealed class HeatPastTheFireball : TerraformingReloaded.Comets.CometZones
    {
        public override double HeatBurn(double metres, TerraformingReloaded.Comets.ZoneReach reach, TerraformingReloaded.Comets.CometSizes sizes) =>
            metres > reach.GroundZero ? LavaBurnPerSecond * sizes.FireballSeconds : 0.0;
    }

    private sealed class UncappedRocks : TerraformingReloaded.Comets.CometZones
    {
        public override int[] Rocks(double[] spotMetres, TerraformingReloaded.Comets.ZoneReach reach, int seed, int cap) =>
            base.Rocks(spotMetres, reach, seed, cap <= 0 ? 0 : int.MaxValue);
    }

    private sealed class RocksEverywhere : TerraformingReloaded.Comets.CometZones
    {
        public override double RockChance(double metres, TerraformingReloaded.Comets.ZoneReach reach) =>
            metres > reach.Inner ? Math.Min(1.0, Math.Pow(reach.Inner / metres, 3.0)) : 0.0;
    }

    private sealed class EvenRocks : TerraformingReloaded.Comets.CometZones
    {
        public override double RockChance(double metres, TerraformingReloaded.Comets.ZoneReach reach) => base.RockChance(metres, reach) > 0.0 ? 0.5 : 0.0;
    }

    private sealed class FarthestRocks : TerraformingReloaded.Comets.CometZones
    {
        public override int[] Rocks(double[] spotMetres, TerraformingReloaded.Comets.ZoneReach reach, int seed, int cap)
        {
            if (spotMetres == null)
            {
                return new int[0];
            }
            int[] all = base.Rocks(spotMetres, reach, seed, int.MaxValue);
            Array.Sort(all, (a, b) => spotMetres[b].CompareTo(spotMetres[a]));
            int n = Math.Max(0, Math.Min(cap, all.Length));
            int[] kept = new int[n];
            Array.Copy(all, kept, n);
            return kept;
        }
    }

    private sealed class EarlyRocks : TerraformingReloaded.Comets.CometZones
    {
        public override double RockSeconds(double metres, double gravity) => gravity > 0.05 ? Math.Sqrt(2.0 * Math.Max(0.0, metres) / gravity) : WeightlessRockSeconds;
    }

    private sealed class OverspeedPush : TerraformingReloaded.Comets.CometRules
    {
        public override Push PushFor(double peakKPa)
        {
            Push push = base.PushFor(peakKPa);
            return push.Band == 3 ? new Push(20.0, push.Up, push.SuitImpulse, 3) : push;
        }
    }

    private sealed class KnockoutPush : TerraformingReloaded.Comets.CometRules
    {
        public override Push PushFor(double peakKPa)
        {
            Push push = base.PushFor(peakKPa);
            return push.Band == 3 ? new Push(push.Away, push.Up, push.SuitImpulse * 2.0, 3) : push;
        }
    }

    private sealed class FlatPush : TerraformingReloaded.Comets.CometRules
    {
        public override Push PushFor(double peakKPa)
        {
            Push push = base.PushFor(peakKPa);
            return push.Band == 1 ? new Push(push.Away, 0.0, 0.0, 1) : push;
        }
    }

    private sealed class StuckSky : TerraformingReloaded.Comets.CometRules
    {
        public override double SkyDim(double scale, double secondsSinceImpact) => base.SkyDim(scale, Math.Min(secondsSinceImpact, SkyFallSeconds));
    }

    private sealed class TwoThirdsYield : TerraformingReloaded.Comets.CometYield
    {
        public override double Kilotons(double moles) => base.Kilotons(1e7) * Math.Pow(base.Kilotons(moles) / base.Kilotons(1e7), 2.0 / 3.0);
    }

    private sealed class LogYield : TerraformingReloaded.Comets.CometYield
    {
        public override double Kilotons(double moles) => base.Kilotons(1e7) * Math.Log10(1.0 + Math.Min(moles, TerraformingReloaded.Comets.CometRules.WaveMolesCap)) / 7.0;
    }

    private sealed class BigYield : TerraformingReloaded.Comets.CometYield
    {
        public override double Kilotons(double moles) => 1.2 * base.Kilotons(moles);
    }

    private sealed class FireballInsideZone : TerraformingReloaded.Comets.CometYield
    {
        public override double DrawnFireballMetres(double kilotons, double fireballZoneMetres) => FireballLawMetres(kilotons);
    }

    private sealed class CubeRootFireball : TerraformingReloaded.Comets.CometYield
    {
        public override double FireballLawMetres(double kilotons) => base.FireballLawMetres(1000.0) * Math.Pow(kilotons / 1000.0, 1.0 / 3.0);
    }

    private sealed class CubeRootCloud : TerraformingReloaded.Comets.CometYield
    {
        public override double CloudTopMetres(double kilotons) => CloudTopMetresAt1Mt * Math.Pow(kilotons / 1000.0, 1.0 / 3.0);
    }

    private sealed class ShortFarClip : TerraformingReloaded.Comets.CometYield
    {
        public override double FarClipMetres(double eyeMetres, double dropMetres, TerraformingReloaded.Comets.CometSizes sizes) => 4.0 * eyeMetres;
    }

    private sealed class LongShow : TerraformingReloaded.Comets.CometYield
    {
        public override double ShowSeconds() => RiseSeconds * 3.0;
    }

    private sealed class LingeringFlash : TerraformingReloaded.Comets.CometLook
    {
        public override double FlashFadeSeconds => 1.0;
    }

    private sealed class WhiteThermal : TerraformingReloaded.Comets.CometLook
    {
        public override double ThermalOverlayMax => 0.97;
    }

    private sealed class WideStemPuffs : TerraformingReloaded.Comets.CometLook
    {
        public override double StemPuffMax => 1.6;
    }

    private sealed class FullScreenSurge : TerraformingReloaded.Comets.CometLook
    {
        public override double SurgeScreenShare => 1.0;
    }

    private sealed class CapFromFireball : TerraformingReloaded.Comets.CometLook
    {
        public override System.Collections.Generic.IList<TerraformingReloaded.Comets.CometLayer> Layers(TerraformingReloaded.Comets.CometSizes sizes)
        {
            var layers = new System.Collections.Generic.List<TerraformingReloaded.Comets.CometLayer>(base.Layers(sizes));
            for (int i = 0; i < layers.Count; i++)
            {
                var l = layers[i];
                if (l.Name.StartsWith("cap ", StringComparison.Ordinal) && l.PuffBasis == "cap")
                {
                    double r = sizes.FireballMetres;
                    layers[i] = new TerraformingReloaded.Comets.CometLayer(l.Name, l.Count, CapPuffMin * 1.5 * r, CapPuffMax * 1.5 * r, l.GrowsTo, l.ScreenShare, l.ReachMetres, l.PuffBasis, l.ReachBasis);
                }
            }
            return layers;
        }
    }

    private sealed class OpaquePuffs : TerraformingReloaded.Comets.CometLook
    {
        public override double PuffAlpha => 0.95;
    }

    private sealed class EarlyClearing : TerraformingReloaded.Comets.CometLook
    {
        public override double CloudFade(double seconds, double showSeconds) => Math.Max(0.0, Math.Min(1.0, (showSeconds - seconds) / 90.0));
    }

    private sealed class OverFed : TerraformingReloaded.Comets.CometLook
    {
        public override double FedRate(int limit, double longestLife, double seconds, double feed) =>
            limit / (0.8 * longestLife) * (1.0 + 2.0 * Math.Exp(-seconds / 40.0)) * 1.35 * Math.Max(0.0, Math.Min(1.0, feed));
    }

    private sealed class UnderFed : TerraformingReloaded.Comets.CometLook
    {
        public override double FedRate(int limit, double longestLife, double seconds, double feed) => 0.5 * base.FedRate(limit, longestLife, seconds, feed);
    }

    private sealed class HalfOpened : TerraformingReloaded.Comets.CometLook
    {
        public override int OpeningBurst(int limit, double shortestLife, double longestLife) => limit / 2;
    }

    /// <summary>The shipped look drawn with a wrong puff.</summary>
    private sealed class PuffOf : TerraformingReloaded.Comets.CometLook
    {
        private readonly TerraformingReloaded.Comets.CometBillow _billow;

        public PuffOf(TerraformingReloaded.Comets.CometBillow billow) => _billow = billow;

        public override TerraformingReloaded.Comets.CometBillow Billow => _billow;
    }

    /// <summary>The shipped look drawn with a wrong flame.</summary>
    private sealed class FlameOf : TerraformingReloaded.Comets.CometLook
    {
        private readonly TerraformingReloaded.Comets.CometFlame _flame;

        public FlameOf(TerraformingReloaded.Comets.CometFlame flame) => _flame = flame;

        public override TerraformingReloaded.Comets.CometFlame Flame => _flame;
    }

    /// <summary>The 0.22 fireball's face: a disc darker toward its rim, as a ball is lit, whose edge falls from full to nothing over 6 % of its radius.</summary>
    private sealed class BallFace : TerraformingReloaded.Comets.CometFlame
    {
        public override void Frame(int frame, int size, float[] alpha, float[] heat)
        {
            double phase = frame / (double)Frames * Math.PI * 2.0;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    double px = (x + 0.5) / size * 2.0 - 1.0, py = (y + 0.5) / size * 2.0 - 1.0;
                    double r = Math.Sqrt(px * px + py * py) + 0.03 * Math.Sin(px * 7.0 + py * 5.0 + phase);
                    int at = y * size + x;
                    double mu = Math.Sqrt(Math.Max(0.0, 1.0 - r * r));
                    alpha[at] = r >= 0.97 ? 0f : (float)Math.Min(1.0, (0.97 - r) / 0.06);
                    heat[at] = r >= 0.97 ? 0f : (float)Math.Min(1.0, 0.9 * (0.35 + 0.65 * Math.Pow(mu, 0.55)));
                }
            }
        }
    }

    private sealed class RoundGlow : TerraformingReloaded.Comets.CometFlame
    {
        public override void Frame(int frame, int size, float[] alpha, float[] heat)
        {
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    double px = (x + 0.5) / size * 2.0 - 1.0, py = (y + 0.5) / size * 2.0 - 1.0;
                    double r2 = px * px + py * py, window = Math.Max(0.0, Math.Min(1.0, (1.0 - Math.Sqrt(r2)) / 0.12));
                    int at = y * size + x;
                    alpha[at] = (float)(Math.Exp(-5.0 * r2) * window * window);
                    heat[at] = (float)(0.9 * Math.Exp(-3.0 * r2) * (1.0 + 0.1 * Math.Sin(px * 13.0 + frame) * Math.Sin(py * 11.0)));
                }
            }
        }
    }

    private sealed class NoTongues : TerraformingReloaded.Comets.CometFlame
    {
        public override double Tongues => 0.0;

        public override double Erosion => 0.0;
    }

    private sealed class FlatFlame : TerraformingReloaded.Comets.CometFlame
    {
        public override double HeatFall => 0.0;
    }

    private sealed class HotRimFlame : TerraformingReloaded.Comets.CometFlame
    {
        public override void Frame(int frame, int size, float[] alpha, float[] heat)
        {
            base.Frame(frame, size, alpha, heat);
            for (int i = 0; i < size * size; i++)
            {
                heat[i] = alpha[i] > 0f ? 1f - 0.8f * heat[i] : 0f;
            }
        }
    }

    private sealed class HardFlame : TerraformingReloaded.Comets.CometFlame
    {
        public override void Frame(int frame, int size, float[] alpha, float[] heat)
        {
            base.Frame(frame, size, alpha, heat);
            for (int i = 0; i < size * size; i++)
            {
                alpha[i] = alpha[i] > 0.3f ? 1f : 0f;
            }
        }
    }

    private sealed class FlameJumpsAtWrap : TerraformingReloaded.Comets.CometFlame
    {
        public override void Frame(int frame, int size, float[] alpha, float[] heat) => base.Frame(frame / 2, size, alpha, heat);
    }

    private sealed class FireBeyondHeat : TerraformingReloaded.Comets.CometLook
    {
        public override double FireReach => 0.7;
    }

    private sealed class FireInsideHeat : TerraformingReloaded.Comets.CometLook
    {
        public override double FireReach => 0.25;
    }

    private sealed class CrowdedFire : TerraformingReloaded.Comets.CometLook
    {
        public override System.Collections.Generic.IList<TerraformingReloaded.Comets.CometLayer> Layers(TerraformingReloaded.Comets.CometSizes sizes)
        {
            var layers = new System.Collections.Generic.List<TerraformingReloaded.Comets.CometLayer>(base.Layers(sizes));
            for (int i = 0; i < layers.Count; i++)
            {
                var l = layers[i];
                if (l.Name == "fire")
                {
                    layers[i] = new TerraformingReloaded.Comets.CometLayer(l.Name, 3 * l.Count, l.PuffMinMetres, l.PuffMaxMetres, l.GrowsTo, l.ScreenShare, l.ReachMetres, l.PuffBasis, l.ReachBasis);
                }
            }
            return layers;
        }
    }

    private sealed class FireFedCold : TerraformingReloaded.Comets.CometLook
    {
        public override double FireFeed(double heat) => 1.0;
    }

    private sealed class HardPuff : TerraformingReloaded.Comets.CometBillow
    {
        public override void Frame(int frame, int size, float[] alpha, float[] shade)
        {
            base.Frame(frame, size, alpha, shade);
            for (int i = 0; i < size * size; i++)
            {
                alpha[i] = alpha[i] > 0.3f ? 1f : 0f;
            }
        }
    }

    private sealed class FullPuff : TerraformingReloaded.Comets.CometBillow
    {
        public override double Softness => 0.0;

        public override double Erosion => 0.0;
    }

    private sealed class PuffLitFromBelow : TerraformingReloaded.Comets.CometBillow
    {
        public override double LightY => -0.92;
    }

    private sealed class PuffJumpsAtWrap : TerraformingReloaded.Comets.CometBillow
    {
        public override void Frame(int frame, int size, float[] alpha, float[] shade) => base.Frame(frame / 2, size, alpha, shade);
    }

    /// <summary>
    /// The Celestial terraforming rules (docs/COMET-ROCKETS.md) by their own check, then wrong rules the
    /// check must catch, then the game's own figures the doc's worked examples rest on, read from the
    /// installed game: the molar masses of the engines' premix and of water, and the methane to oxygen
    /// ratio the game burns.
    /// </summary>
    private static int CheckCelestial()
    {
        int failures = 0;
        string table = TerraformingReloaded.Comets.CelestialSettings.CheckTable();
        failures += Judge(table == null, "celestial settings: " + (table ?? "each at its place, every key once, every default in its own range"));
        string rules = TerraformingReloaded.Comets.CelestialRules.Check(TerraformingReloaded.Comets.CelestialRules.Shipped);
        failures += Judge(rules == null, "celestial rules: " + (rules ?? "flight against the game's ticks, a comet's place along a route over time and where it runs dry, the size multiplier against the planet's size, Cut, the orbit, the zones, the losses, and every default's derivation, the landing area's included"));
        var wrongRules = new (string What, TerraformingReloaded.Comets.CelestialRules Rules)[]
        {
            ("a flight that keeps the mass it started with", new ConstantMassFlight()),
            ("a flight that leaves the engines' mass out", new MasslessEngines()),
            ("a hop whose delta-v is its distance, not twice it", new UndoubledHop()),
            ("a difficulty that multiplies orbit connections too", new DifficultyEverywhere()),
            ("a comet that arrives however little fuel it has", new NeverStranded()),
            ("a Cut that grows past the size multiplier times the site", new UncappedCut()),
            ("an orbit period upside down", new InvertedOrbit()),
            ("passes judged by the zenith's height alone", new UntiltedPasses()),
            ("ground zero growing with the moles, not their cube root", new LinearGroundZero()),
            ("ground zero growing past where the wave stops", new UncappedGroundZero()),
            ("own fuel burnt one to one", new OneToOneFuel()),
            ("a mineral comet that takes more than the planet has", new UnclampedMineral()),
            ("a flight along a route whose mass does not fall as it burns", new ConstantMassProgress()),
            ("a comet that goes on gaining speed once its fuel is gone", new BurnsPastItsFuel()),
            ("progress through a hop counted over the whole route", new WholeRouteProgress()),
            ("a comet that runs dry and is still put at the end of its route", new StrandedAtTheEnd()),
            ("a size multiplier that ignores the planet's size", new FixedSizeMultiplier()),
            ("a size multiplier that falls under 1 on a small planet", new UnflooredSizeMultiplier()),
            ("a Cut cycle that grows past the size multiplier times the site", new UncappedCutCycle()),
            ("a Cut cycle that ignores the drill head's yield", new YieldlessCut()),
            ("a comet whose size multiplier's extra gas weighs", new HeavyMultiplier()),
            ("fuel that moves every methane and oxygen, not only what pairs two to one", new UnpairedFuel()),
            ("fuel that moves one methane to one oxygen", new EvenFuel()),
            ("fuel that moves the same however big the rocket's stores are", new VolumelessFuel()),
            ("a Burn that gives fuel without taking it from the comet", new FreeBurn()),
            ("fuel needed that leaves out the fuel's own weight", new WeightlessFuelNeeded()),
            ("an ice comet whose every gas arrives whole", new WholeArrival()),
            ("a mineral comet that takes all its air from the first gas", new FirstGasMineral()),
            ("a mineral comet that takes the same moles of every gas", new EvenMineral()),
            ("an impact event thrown away when it starts more than a minute ahead", new MinuteAheadEvent()),
            ("an impact event kept however far ahead it starts", new EveryEvent()),
        };
        foreach (var wrong in wrongRules)
        {
            string caught = TerraformingReloaded.Comets.CelestialRules.Check(wrong.Rules);
            failures += Judge(caught != null, "celestial rules check fails " + wrong.What + (caught != null ? ": " + caught : ""));
        }

        // The game's figures under the doc's examples, from the installed game.
        double methane = Mole.MolarMass(Chemistry.GasType.Methane);
        double oxygen = Mole.MolarMass(Chemistry.GasType.Oxygen);
        double premix = TerraformingReloaded.Comets.CelestialRules.PremixKgPerMole(methane, oxygen);
        failures += Judge(Math.Abs(premix - 0.016) < 1e-12,
            string.Format(CultureInfo.InvariantCulture, "the engines' 2:1 premix weighs {0:0.######} kg/mol in the game (methane {1}, oxygen {2} g/mol), as the worked example takes", premix, methane, oxygen));
        double ratio = Combustion.ResultMethaneOxygen.FuelRatio.ToDouble();
        failures += Judge(ratio == TerraformingReloaded.Comets.CelestialRules.MethanePerOxygen,
            "the game burns " + ratio.ToString(CultureInfo.InvariantCulture) + " methane to one oxygen, as a comet feeding its own engines does");
        TerraformingReloaded.Comets.Flight example = TerraformingReloaded.Comets.CelestialRules.Shipped.Fly(18000.0, 2, 16092.0, 383.0, premix);
        failures += Judge(example.Arrives && Math.Abs(example.Seconds - 223.5) < 0.05 && Math.Abs(example.FuelMoles - 16091.7) < 1.0,
            string.Format(CultureInfo.InvariantCulture, "an 18 t comet with two engines flies Mars Orbit to Frozen Vapors (383 delta-v) in {0:0.0} s on {1:N0} mol of the game's premix", example.Seconds, example.FuelMoles));
        double water = Mole.MolarMass(Chemistry.GasType.Water);
        double tonnes = TerraformingReloaded.Comets.CelestialRules.Shipped.MassKg(new[] { 2.3e6 }, new[] { water }) / 1000.0;
        failures += Judge(Math.Abs(tonnes - 248.4) < 0.05,
            string.Format(CultureInfo.InvariantCulture, "a comet of 2.3 million moles of water weighs {0:0.#} t at the game's {1} g/mol", tonnes, water));
        return failures;
    }

    private sealed class ConstantMassFlight : TerraformingReloaded.Comets.CelestialRules
    {
        public override TerraformingReloaded.Comets.Flight Fly(double cometKg, int engines, double fuelMoles, double routeDeltaV, double fuelKgPerMole)
        {
            TerraformingReloaded.Comets.Flight real = base.Fly(cometKg, engines, fuelMoles, routeDeltaV, fuelKgPerMole);
            if (engines <= 0 || !(fuelMoles > 0.0))
            {
                return real;
            }
            double mass = cometKg + EngineMassKg * engines + fuelMoles * fuelKgPerMole;
            double accel = engines * EngineThrustNewtons / mass;
            double flow = engines * EngineMolesPerSecond;
            double seconds = routeDeltaV / accel;
            if (seconds * flow <= fuelMoles)
            {
                return new TerraformingReloaded.Comets.Flight(seconds, seconds * flow, routeDeltaV, 1.0, true);
            }
            double reached = accel * fuelMoles / flow;
            return new TerraformingReloaded.Comets.Flight(fuelMoles / flow, fuelMoles, reached, reached / routeDeltaV, false);
        }
    }

    private sealed class MasslessEngines : TerraformingReloaded.Comets.CelestialRules
    {
        public override TerraformingReloaded.Comets.Flight Fly(double cometKg, int engines, double fuelMoles, double routeDeltaV, double fuelKgPerMole) =>
            base.Fly(cometKg - EngineMassKg * engines, engines, fuelMoles, routeDeltaV, fuelKgPerMole);
    }

    private sealed class UndoubledHop : TerraformingReloaded.Comets.CelestialRules
    {
        public override double HopDeltaV(double mapDistance, bool standardConnection, double difficultyMultiplier) =>
            base.HopDeltaV(mapDistance, standardConnection, difficultyMultiplier) / 2.0;
    }

    private sealed class DifficultyEverywhere : TerraformingReloaded.Comets.CelestialRules
    {
        public override double HopDeltaV(double mapDistance, bool standardConnection, double difficultyMultiplier) =>
            base.HopDeltaV(mapDistance, true, difficultyMultiplier);
    }

    private sealed class NeverStranded : TerraformingReloaded.Comets.CelestialRules
    {
        public override TerraformingReloaded.Comets.Flight Fly(double cometKg, int engines, double fuelMoles, double routeDeltaV, double fuelKgPerMole)
        {
            TerraformingReloaded.Comets.Flight real = base.Fly(cometKg, engines, fuelMoles, routeDeltaV, fuelKgPerMole);
            return real.Arrives || engines <= 0 || !(fuelMoles > 0.0) ? real : new TerraformingReloaded.Comets.Flight(real.Seconds, real.FuelMoles, routeDeltaV, 1.0, true);
        }
    }

    private sealed class UncappedCut : TerraformingReloaded.Comets.CelestialRules
    {
        public override double CometMoles(double siteMoles, double cycles, double sharePerCycle, double sizeMultiplier) =>
            sizeMultiplier * siteMoles * cycles * sharePerCycle;
    }

    private sealed class InvertedOrbit : TerraformingReloaded.Comets.CelestialRules
    {
        public override double OrbitPeriodDays(double orbitSeconds, double playerPeriodDays, double timeScale) =>
            360.0 / (orbitSeconds * playerPeriodDays * timeScale);
    }

    private sealed class UntiltedPasses : TerraformingReloaded.Comets.CelestialRules
    {
        public override TerraformingReloaded.Comets.Pass ClosestPass(double latitudeDegrees, double inclinationDegrees) =>
            new TerraformingReloaded.Comets.Pass(Math.Abs(latitudeDegrees) / 180.0, Math.Abs(latitudeDegrees) / 180.0);
    }

    private sealed class LinearGroundZero : TerraformingReloaded.Comets.CelestialRules
    {
        public override double GroundZeroMetres(double moles, double metresAt1e6) =>
            metresAt1e6 * Math.Min(Math.Max(0.0, moles), TerraformingReloaded.Comets.CometRules.WaveMolesCap) / ZoneReferenceMoles;
    }

    private sealed class UncappedGroundZero : TerraformingReloaded.Comets.CelestialRules
    {
        public override double GroundZeroMetres(double moles, double metresAt1e6) =>
            metresAt1e6 * Math.Pow(Math.Max(0.0, moles) / ZoneReferenceMoles, 1.0 / 3.0);
    }

    private sealed class OneToOneFuel : TerraformingReloaded.Comets.CelestialRules
    {
        public override TerraformingReloaded.Comets.OwnFuel BurnOwnFuel(double methane, double oxygen, double fuelWanted)
        {
            double burnt = Math.Min(fuelWanted, 2.0 * Math.Min(methane, oxygen));
            return new TerraformingReloaded.Comets.OwnFuel(burnt / 2.0, burnt / 2.0);
        }
    }

    private sealed class UnclampedMineral : TerraformingReloaded.Comets.CelestialRules
    {
        public override double MineralRemovedMoles(double cometKg, double airKgPerKg, double planetMoles, double planetGramsPerMole) =>
            base.MineralRemovedMoles(cometKg, airKgPerKg, double.MaxValue, planetGramsPerMole);
    }

    private sealed class ConstantMassProgress : TerraformingReloaded.Comets.CelestialRules
    {
        public override double DeltaVAfter(double cometKg, int engines, double fuelMoles, double seconds, double fuelKgPerMole)
        {
            if (engines <= 0 || !(fuelMoles > 0.0) || !(seconds > 0.0))
            {
                return 0.0;
            }
            double mass = cometKg + EngineMassKg * engines + fuelMoles * fuelKgPerMole;
            return engines * EngineThrustNewtons / mass * Math.Min(seconds, fuelMoles / (engines * EngineMolesPerSecond));
        }
    }

    private sealed class BurnsPastItsFuel : TerraformingReloaded.Comets.CelestialRules
    {
        public override double DeltaVAfter(double cometKg, int engines, double fuelMoles, double seconds, double fuelKgPerMole)
        {
            double burnout = engines > 0 ? fuelMoles / (engines * EngineMolesPerSecond) : 0.0;
            double gained = base.DeltaVAfter(cometKg, engines, fuelMoles, seconds, fuelKgPerMole);
            return seconds > burnout && engines > 0 ? gained + engines * EngineThrustNewtons / (cometKg + EngineMassKg * engines) * (seconds - burnout) : gained;
        }

        public override TerraformingReloaded.Comets.RoutePosition PositionAt(double[] hopDeltaVs, double cometKg, int engines, double fuelMoles, double seconds, double fuelKgPerMole)
        {
            TerraformingReloaded.Comets.RoutePosition real = base.PositionAt(hopDeltaVs, cometKg, engines, fuelMoles, seconds, fuelKgPerMole);
            if (real.Arrived || !real.Settled)
            {
                return real;
            }
            double route = hopDeltaVs.Sum();
            double gained = Math.Min(route, DeltaVAfter(cometKg, engines, fuelMoles, seconds, fuelKgPerMole));
            return new TerraformingReloaded.Comets.RoutePosition(StopAt(hopDeltaVs, gained), gained, gained >= route, gained >= route, seconds, 0.0);
        }
    }

    private sealed class WholeRouteProgress : TerraformingReloaded.Comets.CelestialRules
    {
        public override TerraformingReloaded.Comets.RoutePosition PositionAt(double[] hopDeltaVs, double cometKg, int engines, double fuelMoles, double seconds, double fuelKgPerMole)
        {
            TerraformingReloaded.Comets.RoutePosition real = base.PositionAt(hopDeltaVs, cometKg, engines, fuelMoles, seconds, fuelKgPerMole);
            TerraformingReloaded.Comets.Stop stop = new TerraformingReloaded.Comets.Stop(real.Stop.Hop, Math.Min(1.0, real.DeltaV / hopDeltaVs.Sum()));
            return new TerraformingReloaded.Comets.RoutePosition(stop, real.DeltaV, real.Arrived, real.Settled, real.BurnSeconds, real.FuelLeft);
        }
    }

    private sealed class StrandedAtTheEnd : TerraformingReloaded.Comets.CelestialRules
    {
        public override TerraformingReloaded.Comets.RoutePosition PositionAt(double[] hopDeltaVs, double cometKg, int engines, double fuelMoles, double seconds, double fuelKgPerMole)
        {
            TerraformingReloaded.Comets.RoutePosition real = base.PositionAt(hopDeltaVs, cometKg, engines, fuelMoles, seconds, fuelKgPerMole);
            return real.Settled && !real.Arrived
                ? new TerraformingReloaded.Comets.RoutePosition(new TerraformingReloaded.Comets.Stop(hopDeltaVs.Length - 1, 1.0), hopDeltaVs.Sum(), true, true, real.BurnSeconds, real.FuelLeft)
                : real;
        }
    }

    private sealed class FixedSizeMultiplier : TerraformingReloaded.Comets.CelestialRules
    {
        public override double SizeMultiplier(double standardMultiplier, double planetSize) => standardMultiplier;
    }

    private sealed class UnflooredSizeMultiplier : TerraformingReloaded.Comets.CelestialRules
    {
        public override double SizeMultiplier(double standardMultiplier, double planetSize) => standardMultiplier * planetSize / StandardPlanetSize;
    }

    private sealed class UncappedCutCycle : TerraformingReloaded.Comets.CelestialRules
    {
        public override double CutAdds(double siteAmount, double cometAmount, double sharePerCycle, double sizeMultiplier, double headYield) =>
            sharePerCycle * headYield * sizeMultiplier * siteAmount;
    }

    private sealed class YieldlessCut : TerraformingReloaded.Comets.CelestialRules
    {
        public override double CutAdds(double siteAmount, double cometAmount, double sharePerCycle, double sizeMultiplier, double headYield) =>
            base.CutAdds(siteAmount, cometAmount, sharePerCycle, sizeMultiplier, 1.0);
    }

    private sealed class HeavyMultiplier : TerraformingReloaded.Comets.CelestialRules
    {
        public override double FlightKg(double contentsKg, double massScale, double sizeMultiplierInForce) => base.FlightKg(contentsKg, massScale, 1.0);
    }

    private sealed class UnpairedFuel : TerraformingReloaded.Comets.CelestialRules
    {
        public override TerraformingReloaded.Comets.OwnFuel PremixTransfer(double methane, double oxygen, double storesLitres, double litresPerSecond, double seconds)
        {
            double share = storesLitres > 0.0 ? Math.Min(1.0, litresPerSecond * seconds / storesLitres) : 0.0;
            return new TerraformingReloaded.Comets.OwnFuel(share * methane, share * oxygen);
        }
    }

    private sealed class EvenFuel : TerraformingReloaded.Comets.CelestialRules
    {
        public override TerraformingReloaded.Comets.OwnFuel PremixTransfer(double methane, double oxygen, double storesLitres, double litresPerSecond, double seconds)
        {
            TerraformingReloaded.Comets.OwnFuel real = base.PremixTransfer(methane, oxygen, storesLitres, litresPerSecond, seconds);
            double half = (real.Methane + real.Oxygen) / 2.0;
            return new TerraformingReloaded.Comets.OwnFuel(half, half);
        }
    }

    private sealed class VolumelessFuel : TerraformingReloaded.Comets.CelestialRules
    {
        public override TerraformingReloaded.Comets.OwnFuel PremixTransfer(double methane, double oxygen, double storesLitres, double litresPerSecond, double seconds) =>
            base.PremixTransfer(methane, oxygen, storesLitres > 0.0 ? 1500.0 : 0.0, litresPerSecond, seconds);
    }

    private sealed class FreeBurn : TerraformingReloaded.Comets.CelestialRules
    {
        public override double[] AfterBurn(double[] moles, int methane, int oxygen, double wanted, out double fuelGained)
        {
            base.AfterBurn(moles, methane, oxygen, wanted, out fuelGained);
            return (double[])moles.Clone();
        }
    }

    private sealed class WeightlessFuelNeeded : TerraformingReloaded.Comets.CelestialRules
    {
        public override double FuelNeeded(double cometKg, int engines, double routeDeltaV, double fuelKgPerMole)
        {
            if (engines <= 0)
            {
                return 0.0;
            }
            double dry = cometKg + EngineMassKg * engines;
            return dry * routeDeltaV / (EngineThrustNewtons / (EngineMolesPerSecond * fuelKgPerMole)) / fuelKgPerMole;
        }
    }

    private sealed class WholeArrival : TerraformingReloaded.Comets.CelestialRules
    {
        public override double[] ArrivingGas(double[] moles, double share) => (double[])moles.Clone();
    }

    private sealed class FirstGasMineral : TerraformingReloaded.Comets.CelestialRules
    {
        public override double[] MineralRemoval(double[] airMoles, double[] gramsPerMole, double cometKg, double airKgPerKg)
        {
            double[] removed = base.MineralRemoval(airMoles, gramsPerMole, cometKg, airKgPerKg);
            double total = 0.0;
            foreach (double one in removed)
            {
                total += one;
            }
            double[] first = new double[removed.Length];
            if (first.Length > 0)
            {
                first[0] = Math.Min(total, airMoles[0]);
            }
            return first;
        }
    }

    private sealed class EvenMineral : TerraformingReloaded.Comets.CelestialRules
    {
        public override double[] MineralRemoval(double[] airMoles, double[] gramsPerMole, double cometKg, double airKgPerKg)
        {
            double[] removed = base.MineralRemoval(airMoles, gramsPerMole, cometKg, airKgPerKg);
            double total = 0.0;
            foreach (double one in removed)
            {
                total += one;
            }
            double[] even = new double[removed.Length];
            for (int i = 0; i < even.Length; i++)
            {
                even[i] = Math.Min(airMoles[i], total / even.Length);
            }
            return even;
        }
    }

    /// <summary>What the director did before: every fall longer than 75 s lost its event, so joined players saw no impact.</summary>
    private sealed class MinuteAheadEvent : TerraformingReloaded.Comets.CelestialRules
    {
        public override bool EventTooEarly(double now, double startClock) => now < startClock - 60.0;
    }

    private sealed class EveryEvent : TerraformingReloaded.Comets.CelestialRules
    {
        public override bool EventTooEarly(double now, double startClock) => false;
    }

    /// <summary>
    /// The comet in the sky (docs/COMET-ROCKETS.md, stage 5): the sky rules by their own check, then wrong
    /// rules the check must catch; then the three parts go in, or bind where compiling the patched method
    /// needs Unity. The sky body patches nothing, so it applies here as it does at load.
    /// </summary>
    private static int CheckCometSky()
    {
        int failures = 0;
        string rules = TerraformingReloaded.Comets.CometSkyRules.Check(TerraformingReloaded.Comets.CometSkyRules.Shipped);
        failures += Judge(rules == null, "comet sky rules: " + (rules ?? "Unity's rotations, the day's angle, the scene rotation and the planet's axis in it, a body seen from the planet, a round orbit's place and its pole the tilt from the axis, bearings, the telescope's angles, and its coarse sighting of the comet nearest its boresight"));
        var wrongRules = new (string What, TerraformingReloaded.Comets.CometSkyRules Rules)[]
        {
            ("a scene rotation turned in the wrong order", new SkyTurnedFirst()),
            ("a latitude that tips the sky the wrong way", new SkyLatitudeFlipped()),
            ("a scene rotation that leaves the longitude out", new SkyWithoutLongitude()),
            ("a body seen from itself, not from the planet", new SkySeenBackwards()),
            ("a day that turns once a degree of orbit, not once a day", new SkyDayOfOrbit()),
            ("a planet turning backwards counted forwards", new SkyRetrogradeIgnored()),
            ("an orbit's node taken in degrees", new SkyNodeInDegrees()),
            ("an orbit tilted from the sky's frame, not the planet's equator", new SkyTiltFromFrame()),
            ("a bearing measured from east", new SkyAzimuthFromEast()),
            ("a height measured along north", new SkyHeightFromNorth()),
            ("a telescope tipped up by the height, not down from straight up", new SkyVerticalAsHeight()),
            ("an anomaly that runs at the comet's period over the planet's", new SkyAnomalyInverted()),
            ("a telescope's sighting cut down to the 5 degrees below, not to the nearest", new SightingTruncated()),
            ("a telescope's sighting to the nearest 10 degrees", new SightingTenDegrees()),
            ("a telescope's sighting giving the height, not the angle down from straight up", new SightingHeightAsVertical()),
            ("a telescope's sighting reading north as 360", new SightingNorthAt360()),
            ("a telescope's sighting of a comet below the horizon", new SightingBelowHorizon()),
            ("the first comet above the horizon sighted, not the one nearest the boresight", new NearestFirstUp()),
            ("a comet below the horizon sighted when it is nearest the boresight", new NearestBelowHorizon()),
        };
        foreach (var wrong in wrongRules)
        {
            string caught = TerraformingReloaded.Comets.CometSkyRules.Check(wrong.Rules);
            failures += Judge(caught != null, "comet sky rules check fails " + wrong.What + (caught != null ? ": " + caught : ""));
        }
        var parts = new (string Name, Action<HarmonyLib.Harmony> Apply)[]
        {
            ("comet sky body", _ => TerraformingReloaded.Comets.CometSkyBodies.Apply()),
            ("comet sky safe point", h => TerraformingReloaded.Comets.CometSkyBodies.ApplySafePoint(h, CecilCallNames)),
            ("comet fire control's dish patches", TerraformingReloaded.Comets.CometFireControl.ApplyDishPatches),
            ("comet telescope sighting", TerraformingReloaded.Comets.CometTelescope.Apply),
            ("comet map motherboard icons", TerraformingReloaded.Comets.CometSkyIcons.Apply),
        };
        foreach (var part in parts)
        {
            try
            {
                part.Apply(new HarmonyLib.Harmony("patchcheck." + part.Name.Replace(' ', '.')));
                Console.WriteLine("applied: " + part.Name);
            }
            catch (Exception e) when (e.ToString().Contains("ECall methods must be packaged"))
            {
                Console.WriteLine("bound:   " + part.Name + " (targets found, patch bodies fit; compiling one needs Unity)");
            }
            catch (Exception e)
            {
                Console.WriteLine("FAILED:  " + part.Name + ": " + e.Message);
                failures++;
            }
        }
        return failures;
    }

    /// <summary>
    /// The moment a comet leaves the sky: the game tick's own body, read from the assembly with Mono.Cecil, sets
    /// the sea's level on the main thread before its one switch to other threads and runs the logic tick only
    /// after it; and the order check refuses a tick that does them any other way.
    /// </summary>
    private static int CheckSafePoint()
    {
        int failures = 0;
        MethodInfo tick = HarmonyLib.AccessTools.DeclaredMethod(typeof(Assets.Scripts.GameManager), "GameTick");
        Type machine = tick?.GetCustomAttribute<System.Runtime.CompilerServices.AsyncStateMachineAttribute>()?.StateMachineType;
        MethodInfo body = machine == null ? null : HarmonyLib.AccessTools.DeclaredMethod(machine, "MoveNext");
        if (body == null)
        {
            Console.WriteLine("FAILED:  comet sky safe point: the game tick's body is gone");
            return 1;
        }
        List<string> calls = CecilCallNames(body);
        string order = TerraformingReloaded.Comets.CometSkyBodies.SafePointOrder(calls);
        failures += Judge(order == null, "comet sky safe point: " + (order ?? "the game tick sets the sea's level on the main thread once, then leaves it once for its off-thread work, the logic tick among it, then comes back once"));
        // The game reads the same order through the runtime's own view of the method; it must agree here.
        try
        {
            TerraformingReloaded.Comets.CometSkyBodies.ApplySafePoint(new HarmonyLib.Harmony("patchcheck.safepoint.runtime"));
            Console.WriteLine("checked: comet sky safe point, read through the runtime as the game reads it, takes the game tick's order too");
        }
        catch (Exception e) when (e.ToString().Contains("ECall methods must be packaged"))
        {
            Console.WriteLine("bound:   comet sky safe point through the runtime (the order was read; compiling the patch needs Unity)");
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED:  comet sky safe point through the runtime: " + e.Message);
            failures++;
        }
        int liquid = calls.IndexOf("GlobalAtmosphereLiquid.UpdateLiquid");
        int away = calls.IndexOf("UniTask.SwitchToThreadPool");
        int logic = calls.IndexOf("LogicStack.LogicStackTick");
        var wrongs = new (string What, List<string> Calls)[]
        {
            ("the sea's level set after the tick has left the main thread", Moved(calls, liquid, away + 1)),
            ("the logic tick run before the tick leaves the main thread", Moved(calls, logic, away)),
            ("the tick leaving the main thread twice", Inserted(calls, liquid, "UniTask.SwitchToThreadPool")),
            ("no logic tick at all", calls.Where(c => c != "LogicStack.LogicStackTick").ToList()),
        };
        foreach (var wrong in wrongs)
        {
            string caught = TerraformingReloaded.Comets.CometSkyBodies.SafePointOrder(wrong.Calls);
            failures += Judge(caught != null, "comet sky safe point order check refuses " + wrong.What + (caught != null ? ": " + caught : ""));
        }
        return failures;
    }

    /// <summary>
    /// Ground fire control: its rules by their own check and eleven wrong rules it must catch; the game's own dish
    /// multiplier, called here, against the rule's; the landing's warning; and the part refused while a part it rests
    /// on is off. Here the comets' save only binds (its patches need Unity), so the refusal is what can be seen.
    /// </summary>
    private static int CheckFireControl()
    {
        int failures = 0;
        string rules = TerraformingReloaded.Comets.FireControl.Check(TerraformingReloaded.Comets.FireControl.Shipped);
        failures += Judge(rules == null, "fire control rules: " + (rules ?? "the game's dish multiplier, the link at each dish's full power and never below the horizon, the burn by the rocket rule at its throttle, a compass bearing against the comet's track, Progress and the delta-v still needed, committed for good at Progress 1, the point under the comet laid on the map from the dish, the throw along its bearing 50 m for every m/s, short burns short on the same line, the landing area's edge, and the defaults' derivation"));
        var wrongRules = new (string What, TerraformingReloaded.Comets.FireControl Rules)[]
        {
            ("a dish that puts all its watts on a comet however far off it points", new PointingIgnored()),
            ("a link held with a comet below the horizon", new HorizonIgnored()),
            ("a burn's delta-v as thrust over the mass it started with", new ConstantMassBurn()),
            ("a burn that draws full-throttle fuel at any throttle", new ThrottleBlindFuel()),
            ("coming down judged by the backward push alone, a push to the side counting toward it", new BackwardOnlyProgress()),
            ("the delta-v still needed worked as if the push were straight back", new PushBlindComeDown()),
            ("a burn that gives past its fuel", new BurnPastFuel()),
            ("a push to the right of the comet's travel counted to its left", new LeftForRight()),
            ("a longer throw landing nearer", new LongerThrowNearer()),
            ("a burn cut short thrown as far as its fuel would have taken it, past where it was aimed", new CutShortPastAim()),
            ("a throw that drifts off its line as it falls, the ground turning under it", new ThrowOffTheLine()),
            ("a commitment point by the 0.23 disc, off the map", new DiscCommitPoint()),
            ("a commitment point by the sine of the height, not the angle", new SineCommitPoint()),
            ("a commitment point with east and north swapped", new MirroredCommitPoint()),
            ("a commitment undone by a forward push", new CommitmentUndone()),
            ("a throw counted before the comet is committed", new ThrowBeforeCommit()),
            ("a throw that ignores the fall's seconds", new ThrowIgnoresFall()),
            ("a landing past the landing area's edge", new LandingPastExtent()),
            ("a push to the side before commitment thrown", new SidewaysThrown()),
            ("a throw along the comet's track, as 0.23's orientation was, not its bearing", new ThrowAlongTrack()),
        };
        foreach (var wrong in wrongRules)
        {
            string caught = TerraformingReloaded.Comets.FireControl.Check(wrong.Rules);
            failures += Judge(caught != null, "fire control rules check fails " + wrong.What + (caught != null ? ": " + caught : ""));
        }
        MethodInfo share = HarmonyLib.AccessTools.DeclaredMethod(typeof(Assets.Scripts.Objects.Electrical.SatelliteDish), "DegreesToWattageMultiplierPlaceholder", new[] { typeof(float) });
        if (share == null)
        {
            Console.WriteLine("FAILED:  fire control: a Satellite dish no longer has its watts multiplier");
            failures++;
        }
        else
        {
            string differs = TerraformingReloaded.Comets.CometFireControl.CompareShare(share, out bool compared);
            if (compared)
            {
                failures += Judge(differs == null, "fire control: the game's own dish multiplier, every quarter degree from 0 to 180, " + (differs ?? "is the rule's"));
            }
            else
            {
                Console.WriteLine("bound:   fire control: the game's dish multiplier was found but could not be called outside a dish here");
            }
        }
        string warning = TerraformingReloaded.Comets.CometLand.CheckWarning();
        failures += Judge(warning == null, "comet landing warning: " + (warning ?? "the seconds to impact, a player's distance and compass direction from it, or where it lands with no player, and what it brings or takes"));
        bool refused = false;
        try
        {
            TerraformingReloaded.Comets.CometFireControl.Apply(new HarmonyLib.Harmony("patchcheck.fire.control"));
        }
        catch (InvalidOperationException e)
        {
            refused = e.Message.Contains("a part a comet's landing needs is off");
        }
        failures += Judge(refused && !TerraformingReloaded.Comets.CometFireControl.Installed && !TerraformingReloaded.Comets.CometLand.Installed,
            "comet fire control is refused while a part its landing rests on is off, as one is outside Unity");
        return failures;
    }

    /// <summary>
    /// The planet size as the mod reads it from a config file at a start, through its own config binding: the
    /// size a player wrote in the file beside Custom counts, and a preset keeps the size typed for Custom.
    /// </summary>
    private static int CheckSizeConfig()
    {
        int failures = 0;
        var cases = new (string What, string Preset, string Custom, string Typed, double Size, double Shown, double Kept)[]
        {
            ("a custom size changed by hand in the file is the size in force", "Custom", "0.02", "0.05", 0.02, 0.02, 0.02),
            ("a custom size left alone stays", "Custom", "0.05", "0.05", 0.05, 0.05, 0.05),
            ("a file from before the kept size carries its custom size over", "Custom", "0.03", null, 0.03, 0.03, 0.03),
            ("a preset is in force and shown, and the size typed for Custom is kept", "Long", "0.25", "0.03", 0.25, 0.25, 0.03),
        };
        double before = TerraformingReloaded.Settings.PlanetSize;
        foreach (var one in cases)
        {
            string file = Path.Combine(Path.GetTempPath(), "tr-patchcheck-" + Guid.NewGuid().ToString("N") + ".cfg");
            try
            {
                File.WriteAllText(file, "[Pace]\n\nPlanetSize = " + one.Preset + "\n\nCustomPlanetSize = " + one.Custom + "\n"
                    + (one.Typed == null ? "" : "\nCustomPlanetSizeTyped = " + one.Typed + "\n"));
                var config = new BepInEx.Configuration.ConfigFile(file, false);
                // The plugin as the game holds it, without its start: only the config binding runs.
                object plugin = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(TerraformingReloaded.Plugin));
                typeof(BepInEx.BaseUnityPlugin).GetField("<Config>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(plugin, config);
                typeof(TerraformingReloaded.Plugin).GetMethod("BindConfig", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(plugin, null);
                config.TryGetEntry("Pace", "CustomPlanetSize", out BepInEx.Configuration.ConfigEntry<double> shown);
                config.TryGetEntry("Pace", "CustomPlanetSizeTyped", out BepInEx.Configuration.ConfigEntry<double> kept);
                double size = TerraformingReloaded.Settings.PlanetSize;
                failures += Judge(size == one.Size && shown.Value == one.Shown && kept.Value == one.Kept,
                    string.Format(CultureInfo.InvariantCulture, "planet size from the config file: {0} (in force {1}, shown {2}, kept for Custom {3})", one.What, size, shown.Value, kept.Value));
            }
            catch (Exception e)
            {
                Console.WriteLine("FAILED:  planet size from the config file: " + one.What + ": " + (e.InnerException ?? e));
                failures++;
            }
            finally
            {
                File.Delete(file);
            }
        }
        TerraformingReloaded.Settings.PlanetSize = before;
        return failures;
    }

    /// <summary>
    /// The world being played saved over another station (the console's "save (name)"): the settings file in
    /// that station's folder has to stop being the other world's, above all its pressure ceiling. The game's
    /// save itself needs the game; here the folder is a made-up one and the mod's part of it is run on it.
    /// </summary>
    private static int CheckSaveOver()
    {
        int failures = 0;
        MethodInfo save = typeof(Assets.Scripts.Serialization.SaveHelper).GetMethod("DoSave", BindingFlags.Static | BindingFlags.NonPublic, null,
            new[] { typeof(string), typeof(System.Threading.CancellationToken) }, null);
        failures += Judge(save != null && save.GetParameters()[0].Name == "stationName" && save.ReturnType == typeof(UniTask<Assets.Scripts.Serialization.SaveResult>), "save over another station: the game's save over a folder is where the mod hooks it");

        // The first save of a world just made is the game's new save, which makes the folder. The save over a folder
        // makes none, so a world that has no folder yet cannot be taken for one saved over another station.
        List<string> Body(string name)
        {
            Type machine = typeof(Assets.Scripts.Serialization.SaveHelper).GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Single(m => m.Name == name)
                .GetCustomAttribute<System.Runtime.CompilerServices.AsyncStateMachineAttribute>()?.StateMachineType;
            return machine == null ? new List<string>() : CecilCallNames(machine.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public));
        }
        List<string> first = Body("DoNewSave");
        List<string> over = Body("DoSave");
        failures += Judge(first.Contains("SaveHelper.CreateSaveDirectory") && !first.Contains("SaveHelper.DoSave") && over.Contains("SaveHelper.Save") && !over.Contains("SaveHelper.CreateSaveDirectory"),
            "save over another station: the first save of a new world makes its folder and never goes through the save over a folder");

        const string Old = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<TerraformingReloaded Version=\"1\"><MaxPressureKPa>100</MaxPressureKPa><GhgResponseScale>1</GhgResponseScale><SpaceDeletesGas>true</SpaceDeletesGas></TerraformingReloaded>";
        string folder = Path.Combine(Path.GetTempPath(), "tr-patchcheck-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(folder, TerraformingReloaded.Patching.Sidecar.FileName);
        string aside = Path.Combine(folder, TerraformingReloaded.Patching.Sidecar.ReplacedFileName);
        var serializer = new System.Xml.Serialization.XmlSerializer(typeof(TerraformingReloaded.Patching.SidecarFile));
        TerraformingReloaded.Patching.SidecarFile Read()
        {
            using (FileStream stream = File.OpenRead(file))
            {
                return (TerraformingReloaded.Patching.SidecarFile)serializer.Deserialize(stream);
            }
        }
        // The mod's part around one save of the game's, whose answer is given.
        UniTask<Assets.Scripts.Serialization.SaveResult> Around(UniTask<Assets.Scripts.Serialization.SaveResult> game)
        {
            TerraformingReloaded.Patching.Sidecar.SaveOverPostfix(ref game, TerraformingReloaded.Patching.Sidecar.Over("B", folder));
            return game;
        }
        void Saved() => Around(UniTask.FromResult(Assets.Scripts.Serialization.SaveResult.Succeed)).GetAwaiter().GetResult();
        double scale = TerraformingReloaded.Effective.GhgResponseScale;
        try
        {
            Directory.CreateDirectory(folder);
            // Two names that differ by case only: one folder on most systems, two where the file system tells them apart.
            string upper = Path.Combine(folder, "Base");
            string lower = Path.Combine(folder, "base");
            Directory.CreateDirectory(upper);
            failures += Judge(TerraformingReloaded.Patching.Sidecar.SameFolder(upper, upper + Path.DirectorySeparatorChar) && TerraformingReloaded.Patching.Sidecar.SameFolder(upper, lower),
                "save over another station: a folder is its own by any spelling while there is only one, so a world never loses its settings to a name typed in other case");
            Directory.CreateDirectory(lower);
            bool two = Directory.GetDirectories(folder).Length == 2;
            failures += Judge(TerraformingReloaded.Patching.Sidecar.SameFolder(upper, lower) == !two,
                "save over another station: " + (two ? "two stations whose names differ by case only are two" : "this file system has one folder for both cases"));
            failures += Judge(TerraformingReloaded.Patching.Sidecar.SameFolder(Path.Combine(folder, "gone", "Base"), Path.Combine(folder, "gone", "base")),
                "save over another station: names that differ by case only, where nobody can look, count as one folder");
            File.WriteAllText(file, Old);
            TerraformingReloaded.Effective.NoCeiling();
            TerraformingReloaded.Effective.NoSpaceDeletion();
            TerraformingReloaded.Effective.GhgResponseScale = 2.5;

            // A save that does not work leaves the other world there, so its settings have to stay too.
            bool Untouched() => File.ReadAllText(file) == Old && !File.Exists(aside);
            var answer = Around(UniTask.FromResult(Assets.Scripts.Serialization.SaveResult.Fail("no main save"))).GetAwaiter().GetResult();
            failures += Judge(Untouched() && !answer.Success && answer.Message == "no main save",
                "save over another station: a save that fails leaves that station its own settings, and its answer is handed on");
            bool thrown = false;
            try
            {
                Around(UniTask.FromException<Assets.Scripts.Serialization.SaveResult>(new IOException("disk full"))).GetAwaiter().GetResult();
            }
            catch (IOException)
            {
                thrown = true;
            }
            failures += Judge(Untouched() && thrown, "save over another station: a save that breaks off leaves that station its own settings, and its error is handed on");
            var running = new UniTaskCompletionSource<Assets.Scripts.Serialization.SaveResult>();
            UniTask<Assets.Scripts.Serialization.SaveResult> pending = Around(running.Task);
            bool early = !Untouched();
            // The world plays on while the save is written; the file gets what was in force when it began.
            TerraformingReloaded.Effective.GhgResponseScale = 3.5;
            running.TrySetResult(Assets.Scripts.Serialization.SaveResult.Succeed);
            failures += Judge(!early && pending.GetAwaiter().GetResult().Success && Read().GhgResponseScale == 2.5,
                "save over another station: that station's settings are replaced only when the save is done, with those the save began with");
            TerraformingReloaded.Effective.GhgResponseScale = 2.5;
            File.Delete(aside);
            File.WriteAllText(file, Old);

            Saved();
            TerraformingReloaded.Patching.SidecarFile read = Read();
            failures += Judge(read.MaxPressureKPa == null && read.SpaceDeletesGas == false,
                "save over another station: a world with no pressure ceiling does not get the other station's, nor its loss of gas to space");
            failures += Judge(read.GhgResponseScale == 2.5, "save over another station: the save there keeps the settings it was played with");
            failures += Judge(File.Exists(aside) && File.ReadAllText(aside) == Old, "save over another station: the other station's settings are kept in a copy");

            TerraformingReloaded.Effective.CeilingByConsoleCommand(50.0);
            Saved();
            failures += Judge(Read().MaxPressureKPa == null, "save over another station: a ceiling of the world being played is not put on the older saves there");
            failures += Judge(File.Exists(aside) && File.ReadAllText(aside) == Old, "save over another station: a second save does not replace that copy");
            failures += Judge(TerraformingReloaded.Effective.MaxPressureKPa == 50.0 && TerraformingReloaded.Patching.Sidecar.FilePath == null,
                "save over another station: the world being played keeps its own ceiling and its own place");

            string later = Old.Replace("Version=\"1\"", "Version=\"99\"");
            File.WriteAllText(file, later);
            Saved();
            failures += Judge(File.ReadAllText(file) == later, "save over another station: a file from a later version of the mod is not written over");
        }
        catch (Exception e)
        {
            Console.WriteLine("FAILED:  save over another station: " + e);
            failures++;
        }
        finally
        {
            TerraformingReloaded.Effective.NoCeiling();
            TerraformingReloaded.Effective.GhgResponseScale = scale;
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
        return failures;
    }

    private sealed class PointingIgnored : TerraformingReloaded.Comets.FireControl
    {
        public override double WattsShare(double degrees) => 1.0;
    }

    private sealed class HorizonIgnored : TerraformingReloaded.Comets.FireControl
    {
        public override bool Linked(bool working, double heightDegrees, double degreesOff, double fovDegrees, double settingWatts, double neededWatts) =>
            base.Linked(working, 45.0, degreesOff, fovDegrees, settingWatts, neededWatts);
    }

    private sealed class ConstantMassBurn : TerraformingReloaded.Comets.FireControl
    {
        public override TerraformingReloaded.Comets.Push Segment(double cometKg, int engines, double fuelMoles, double throttle, double seconds, double fuelKgPerMole)
        {
            TerraformingReloaded.Comets.Push push = base.Segment(cometKg, engines, fuelMoles, throttle, seconds, fuelKgPerMole);
            double mass = cometKg + TerraformingReloaded.Comets.CelestialRules.EngineMassKg * engines + fuelMoles * fuelKgPerMole;
            double burnt = push.Spent / (engines * TerraformingReloaded.Comets.CelestialRules.EngineMolesPerSecond);
            return new TerraformingReloaded.Comets.Push(engines * TerraformingReloaded.Comets.CelestialRules.EngineThrustNewtons / mass * burnt, push.Spent);
        }
    }

    private sealed class ThrottleBlindFuel : TerraformingReloaded.Comets.FireControl
    {
        public override TerraformingReloaded.Comets.Push Segment(double cometKg, int engines, double fuelMoles, double throttle, double seconds, double fuelKgPerMole)
        {
            TerraformingReloaded.Comets.Push push = base.Segment(cometKg, engines, fuelMoles, throttle, seconds, fuelKgPerMole);
            return new TerraformingReloaded.Comets.Push(push.DeltaV, throttle > 0.0 ? Math.Min(fuelMoles, engines * TerraformingReloaded.Comets.CelestialRules.EngineMolesPerSecond * seconds) : 0.0);
        }
    }

    private sealed class BackwardOnlyProgress : TerraformingReloaded.Comets.FireControl
    {
        public override double Progress(double backward, double right, double orbitSpeed, double deorbitDeltaV) => backward / deorbitDeltaV;
    }

    private sealed class LeftForRight : TerraformingReloaded.Comets.FireControl
    {
        public override double PushFromTrack(double pushBearing, double trackBearing) => -base.PushFromTrack(pushBearing, trackBearing);
    }

    private sealed class LongerThrowNearer : TerraformingReloaded.Comets.FireControl
    {
        public override TerraformingReloaded.Comets.GroundPoint Landing(TerraformingReloaded.Comets.GroundPoint commit, double throwEast, double throwNorth, double fallSeconds, double extent)
        {
            double speed = Math.Sqrt(throwEast * throwEast + throwNorth * throwNorth);
            double k = speed > 0.0 ? 100.0 / speed : 0.0;
            return base.Landing(commit, throwEast * k, throwNorth * k, fallSeconds, extent);
        }
    }

    private sealed class CutShortPastAim : TerraformingReloaded.Comets.FireControl
    {
        public override TerraformingReloaded.Comets.Burnt Advance(TerraformingReloaded.Comets.Burnt from, double cometKg, int engines, double fuelMoles, double throttle, double pushBearing,
            double trackBearing, double seconds, double orbitSpeed, double deorbitDeltaV, double fuelKgPerMole)
        {
            TerraformingReloaded.Comets.Burnt real = base.Advance(from, cometKg, engines, fuelMoles, throttle, pushBearing, trackBearing, seconds, orbitSpeed, deorbitDeltaV, fuelKgPerMole);
            if (!real.Committed)
            {
                return real;
            }
            TerraformingReloaded.Comets.Burnt all = base.Advance(from, cometKg, engines, fuelMoles, throttle, pushBearing, trackBearing, 1e9, orbitSpeed, deorbitDeltaV, fuelKgPerMole);
            return new TerraformingReloaded.Comets.Burnt(real.Backward, real.Right, true, all.ThrowEast, all.ThrowNorth, real.Spent, real.Seconds, real.FuelOut, real.CommitAfter);
        }
    }

    private sealed class ThrowOffTheLine : TerraformingReloaded.Comets.FireControl
    {
        public override TerraformingReloaded.Comets.GroundPoint Landing(TerraformingReloaded.Comets.GroundPoint commit, double throwEast, double throwNorth, double fallSeconds, double extent)
        {
            double turn = 15.0 * Math.PI / 180.0;
            return base.Landing(commit, throwEast * Math.Cos(turn) + throwNorth * Math.Sin(turn), throwNorth * Math.Cos(turn) - throwEast * Math.Sin(turn), fallSeconds, extent);
        }
    }

    private sealed class DiscCommitPoint : TerraformingReloaded.Comets.FireControl
    {
        public override TerraformingReloaded.Comets.GroundPoint CommitPoint(double centreX, double centreZ, TerraformingReloaded.Comets.SkyVector seen, double half)
        {
            double length = seen.Length;
            double flat = Math.Sqrt(seen.X * seen.X + seen.Z * seen.Z);
            double height = Math.Asin(seen.Y / length) * 180.0 / Math.PI;
            double distance = 5100.0 * (90.0 - height) / 180.0;
            return flat > 1e-12 * length
                ? new TerraformingReloaded.Comets.GroundPoint(centreX + seen.X / flat * distance, centreZ + seen.Z / flat * distance)
                : new TerraformingReloaded.Comets.GroundPoint(centreX, centreZ);
        }
    }

    private sealed class SineCommitPoint : TerraformingReloaded.Comets.FireControl
    {
        public override TerraformingReloaded.Comets.GroundPoint CommitPoint(double centreX, double centreZ, TerraformingReloaded.Comets.SkyVector seen, double half)
        {
            double length = seen.Length;
            double flat = Math.Sqrt(seen.X * seen.X + seen.Z * seen.Z);
            if (!(flat > 1e-12 * length))
            {
                return new TerraformingReloaded.Comets.GroundPoint(centreX, centreZ);
            }
            double bearing = BearingOf(seen.X, seen.Z);
            double distance = ToEdge(centreX, centreZ, bearing, half) * Math.Max(0.0, Math.Min(1.0, 1.0 - seen.Y / length));
            return new TerraformingReloaded.Comets.GroundPoint(centreX + seen.X / flat * distance, centreZ + seen.Z / flat * distance);
        }
    }

    private sealed class MirroredCommitPoint : TerraformingReloaded.Comets.FireControl
    {
        public override TerraformingReloaded.Comets.GroundPoint CommitPoint(double centreX, double centreZ, TerraformingReloaded.Comets.SkyVector seen, double half) =>
            base.CommitPoint(centreX, centreZ, new TerraformingReloaded.Comets.SkyVector(seen.Z, seen.Y, seen.X), half);
    }

    private sealed class CommitmentUndone : TerraformingReloaded.Comets.FireControl
    {
        public override TerraformingReloaded.Comets.Burnt Advance(TerraformingReloaded.Comets.Burnt from, double cometKg, int engines, double fuelMoles, double throttle, double pushBearing,
            double trackBearing, double seconds, double orbitSpeed, double deorbitDeltaV, double fuelKgPerMole)
        {
            // Progress worked through the whole burn, as 0.23 had it: every push against the orbit, committed only while it stays past 1.
            double lasts = SecondsOfFuel(engines, fuelMoles, throttle);
            double burnt = Math.Min(Math.Max(0.0, seconds), lasts);
            TerraformingReloaded.Comets.Push push = Segment(cometKg, engines, fuelMoles, throttle, burnt, fuelKgPerMole);
            Along(push.DeltaV, PushFromTrack(pushBearing, trackBearing), out double b, out double r);
            double backward = from.Backward + b;
            double right = from.Right + r;
            bool committed = Progress(backward, right, orbitSpeed, deorbitDeltaV) >= 1.0;
            double after = committed && !from.Committed ? burnt : double.NaN;
            return new TerraformingReloaded.Comets.Burnt(backward, right, committed, from.ThrowEast, from.ThrowNorth, push.Spent, burnt, Math.Max(0.0, seconds) >= lasts, after);
        }
    }

    private sealed class ThrowBeforeCommit : TerraformingReloaded.Comets.FireControl
    {
        public override TerraformingReloaded.Comets.Burnt Advance(TerraformingReloaded.Comets.Burnt from, double cometKg, int engines, double fuelMoles, double throttle, double pushBearing,
            double trackBearing, double seconds, double orbitSpeed, double deorbitDeltaV, double fuelKgPerMole)
        {
            TerraformingReloaded.Comets.Burnt real = base.Advance(from, cometKg, engines, fuelMoles, throttle, pushBearing, trackBearing, seconds, orbitSpeed, deorbitDeltaV, fuelKgPerMole);
            TerraformingReloaded.Comets.Push all = Segment(cometKg, engines, fuelMoles, throttle, real.Seconds, fuelKgPerMole);
            Compass(pushBearing, out double east, out double north);
            return new TerraformingReloaded.Comets.Burnt(real.Backward, real.Right, real.Committed, from.ThrowEast + all.DeltaV * east, from.ThrowNorth + all.DeltaV * north, real.Spent,
                real.Seconds, real.FuelOut, real.CommitAfter);
        }
    }

    private sealed class ThrowIgnoresFall : TerraformingReloaded.Comets.FireControl
    {
        public override TerraformingReloaded.Comets.GroundPoint Landing(TerraformingReloaded.Comets.GroundPoint commit, double throwEast, double throwNorth, double fallSeconds, double extent) =>
            base.Landing(commit, throwEast, throwNorth, 1.0, extent);
    }

    private sealed class LandingPastExtent : TerraformingReloaded.Comets.FireControl
    {
        public override TerraformingReloaded.Comets.GroundPoint Landing(TerraformingReloaded.Comets.GroundPoint commit, double throwEast, double throwNorth, double fallSeconds, double extent) =>
            base.Landing(commit, throwEast, throwNorth, fallSeconds, double.MaxValue);
    }

    private sealed class SidewaysThrown : TerraformingReloaded.Comets.FireControl
    {
        public override TerraformingReloaded.Comets.Burnt Advance(TerraformingReloaded.Comets.Burnt from, double cometKg, int engines, double fuelMoles, double throttle, double pushBearing,
            double trackBearing, double seconds, double orbitSpeed, double deorbitDeltaV, double fuelKgPerMole)
        {
            TerraformingReloaded.Comets.Burnt real = base.Advance(from, cometKg, engines, fuelMoles, throttle, pushBearing, trackBearing, seconds, orbitSpeed, deorbitDeltaV, fuelKgPerMole);
            if (from.Committed)
            {
                return real;
            }
            double side = real.Right - from.Right;
            Compass(trackBearing + 90.0, out double east, out double north);
            return new TerraformingReloaded.Comets.Burnt(real.Backward, real.Right, real.Committed, real.ThrowEast + side * east, real.ThrowNorth + side * north, real.Spent,
                real.Seconds, real.FuelOut, real.CommitAfter);
        }
    }

    private sealed class ThrowAlongTrack : TerraformingReloaded.Comets.FireControl
    {
        public override TerraformingReloaded.Comets.Burnt Advance(TerraformingReloaded.Comets.Burnt from, double cometKg, int engines, double fuelMoles, double throttle, double pushBearing,
            double trackBearing, double seconds, double orbitSpeed, double deorbitDeltaV, double fuelKgPerMole)
        {
            double asTrack = double.IsNaN(trackBearing) ? pushBearing : trackBearing + 180.0 - pushBearing;
            TerraformingReloaded.Comets.Burnt real = base.Advance(from, cometKg, engines, fuelMoles, throttle, pushBearing, trackBearing, seconds, orbitSpeed, deorbitDeltaV, fuelKgPerMole);
            double dx = real.ThrowEast - from.ThrowEast;
            double dz = real.ThrowNorth - from.ThrowNorth;
            double speed = Math.Sqrt(dx * dx + dz * dz);
            Compass(asTrack, out double east, out double north);
            return new TerraformingReloaded.Comets.Burnt(real.Backward, real.Right, real.Committed, from.ThrowEast + speed * east, from.ThrowNorth + speed * north, real.Spent,
                real.Seconds, real.FuelOut, real.CommitAfter);
        }
    }

    private sealed class PushBlindComeDown : TerraformingReloaded.Comets.FireControl
    {
        public override double DeltaVToComeDown(double backward, double right, double pushDegrees, double orbitSpeed, double deorbitDeltaV) =>
            base.DeltaVToComeDown(backward, right, 0.0, orbitSpeed, deorbitDeltaV);
    }

    private sealed class BurnPastFuel : TerraformingReloaded.Comets.FireControl
    {
        public override TerraformingReloaded.Comets.Push Segment(double cometKg, int engines, double fuelMoles, double throttle, double seconds, double fuelKgPerMole) =>
            base.Segment(cometKg, engines, 1e9, throttle, seconds, fuelKgPerMole);
    }

    private static List<string> Moved(List<string> calls, int from, int to)
    {
        List<string> moved = new List<string>(calls);
        string one = moved[from];
        moved.RemoveAt(from);
        moved.Insert(Math.Min(to, moved.Count), one);
        return moved;
    }

    private static List<string> Inserted(List<string> calls, int at, string call)
    {
        List<string> more = new List<string>(calls);
        more.Insert(at, call);
        return more;
    }

    /// <summary>Every call a method makes, in its code's order, as declaring type and name, read through Mono.Cecil.</summary>
    private static List<string> CecilCallNames(MethodBase method)
    {
        string path = method.Module.FullyQualifiedName;
        if (!Modules.TryGetValue(path, out object read))
        {
            read = Mono.Cecil.ModuleDefinition.ReadModule(path);
            Modules[path] = read;
        }
        Mono.Cecil.MethodDefinition definition = ((Mono.Cecil.ModuleDefinition)read).LookupToken(method.MetadataToken) as Mono.Cecil.MethodDefinition;
        if (definition == null || !definition.HasBody)
        {
            throw new InvalidOperationException("Mono.Cecil did not find the body of " + method.DeclaringType + "." + method.Name);
        }
        return definition.Body.Instructions
            .Where(i => (i.OpCode == Mono.Cecil.Cil.OpCodes.Call || i.OpCode == Mono.Cecil.Cil.OpCodes.Callvirt) && i.Operand is Mono.Cecil.MethodReference)
            .Select(i => ((Mono.Cecil.MethodReference)i.Operand).DeclaringType.Name + "." + ((Mono.Cecil.MethodReference)i.Operand).Name)
            .ToList();
    }

    private sealed class SkyTurnedFirst : TerraformingReloaded.Comets.CometSkyRules
    {
        public override TerraformingReloaded.Comets.SkyRotation SceneRotation(TerraformingReloaded.Comets.SkyFrame frame, double simulationTime) =>
            TerraformingReloaded.Comets.SkyRotation.AngleAxis(DayAngle(frame, simulationTime) + frame.LongitudeDegrees, frame.Axis)
            * TerraformingReloaded.Comets.SkyRotation.AngleAxis(-90.0, TerraformingReloaded.Comets.SkyVector.Right)
            * TerraformingReloaded.Comets.SkyRotation.AngleAxis(frame.LatitudeDegrees, TerraformingReloaded.Comets.SkyVector.Right);
    }

    private sealed class SkyLatitudeFlipped : TerraformingReloaded.Comets.CometSkyRules
    {
        public override TerraformingReloaded.Comets.SkyRotation SceneRotation(TerraformingReloaded.Comets.SkyFrame frame, double simulationTime) =>
            TerraformingReloaded.Comets.SkyRotation.AngleAxis(-90.0, TerraformingReloaded.Comets.SkyVector.Right)
            * TerraformingReloaded.Comets.SkyRotation.AngleAxis(-frame.LatitudeDegrees, TerraformingReloaded.Comets.SkyVector.Right)
            * TerraformingReloaded.Comets.SkyRotation.AngleAxis(DayAngle(frame, simulationTime) + frame.LongitudeDegrees, frame.Axis);
    }

    private sealed class SkyWithoutLongitude : TerraformingReloaded.Comets.CometSkyRules
    {
        public override TerraformingReloaded.Comets.SkyRotation SceneRotation(TerraformingReloaded.Comets.SkyFrame frame, double simulationTime) =>
            TerraformingReloaded.Comets.SkyRotation.AngleAxis(-90.0, TerraformingReloaded.Comets.SkyVector.Right)
            * TerraformingReloaded.Comets.SkyRotation.AngleAxis(frame.LatitudeDegrees, TerraformingReloaded.Comets.SkyVector.Right)
            * TerraformingReloaded.Comets.SkyRotation.AngleAxis(DayAngle(frame, simulationTime), frame.Axis);
    }

    private sealed class SkySeenBackwards : TerraformingReloaded.Comets.CometSkyRules
    {
        public override TerraformingReloaded.Comets.SkyVector SkyDirection(TerraformingReloaded.Comets.SkyFrame frame, double simulationTime, TerraformingReloaded.Comets.SkyVector planetLessBody) =>
            base.SkyDirection(frame, simulationTime, -planetLessBody);
    }

    private sealed class SkyDayOfOrbit : TerraformingReloaded.Comets.CometSkyRules
    {
        public override double DayAngle(TerraformingReloaded.Comets.SkyFrame frame, double simulationTime) => (float)((frame.EpochDegrees + simulationTime) % 360.0);
    }

    private sealed class SkyRetrogradeIgnored : TerraformingReloaded.Comets.CometSkyRules
    {
        public override double DayAngle(TerraformingReloaded.Comets.SkyFrame frame, double simulationTime) =>
            base.DayAngle(new TerraformingReloaded.Comets.SkyFrame(frame.Axis, frame.LatitudeDegrees, frame.LongitudeDegrees, frame.EpochDegrees, frame.SolDegreesPerDay, false, frame.PeriodDays, frame.TimeScale), simulationTime);
    }

    private sealed class SkyNodeInDegrees : TerraformingReloaded.Comets.CometSkyRules
    {
        public override TerraformingReloaded.Comets.SkyVector OrbitOffset(TerraformingReloaded.Comets.SkyOrbit orbit, double anomalyDegrees) =>
            base.OrbitOffset(new TerraformingReloaded.Comets.SkyOrbit(orbit.PeriodDays, orbit.InclinationDegrees, orbit.AscendingNodeRadians * Math.PI / 180.0,
                orbit.PeriapsisRadians, orbit.SemiMajorAxisAu, orbit.EpochDegrees), anomalyDegrees);
    }

    private sealed class SkyTiltFromFrame : TerraformingReloaded.Comets.CometSkyRules
    {
        public override TerraformingReloaded.Comets.SkyOrbit OrbitFor(TerraformingReloaded.Comets.SkyFrame frame, double orbitSeconds, double tiltDegrees, double phaseDegrees, double semiMajorAxisAu)
        {
            TerraformingReloaded.Comets.SkyOrbit right = base.OrbitFor(frame, orbitSeconds, tiltDegrees, phaseDegrees, semiMajorAxisAu);
            return new TerraformingReloaded.Comets.SkyOrbit(right.PeriodDays, (float)tiltDegrees, 0.0, 0.0, semiMajorAxisAu, right.EpochDegrees);
        }
    }

    private sealed class SkyAzimuthFromEast : TerraformingReloaded.Comets.CometSkyRules
    {
        public override TerraformingReloaded.Comets.Bearing BearingOf(TerraformingReloaded.Comets.SkyVector direction)
        {
            TerraformingReloaded.Comets.Bearing right = base.BearingOf(direction);
            double azimuth = Math.Atan2(direction.Z, direction.X) * 180.0 / Math.PI;
            return new TerraformingReloaded.Comets.Bearing(azimuth < 0.0 ? azimuth + 360.0 : azimuth, right.Height);
        }
    }

    private sealed class SkyHeightFromNorth : TerraformingReloaded.Comets.CometSkyRules
    {
        public override TerraformingReloaded.Comets.Bearing BearingOf(TerraformingReloaded.Comets.SkyVector direction)
        {
            TerraformingReloaded.Comets.Bearing right = base.BearingOf(direction);
            double length = direction.Length;
            return new TerraformingReloaded.Comets.Bearing(right.Azimuth, length > 0.0 ? Math.Asin(direction.Z / length) * 180.0 / Math.PI : 0.0);
        }
    }

    private sealed class SkyVerticalAsHeight : TerraformingReloaded.Comets.CometSkyRules
    {
        public override TerraformingReloaded.Comets.TelescopeAim AimFor(TerraformingReloaded.Comets.Bearing bearing) =>
            new TerraformingReloaded.Comets.TelescopeAim(bearing.Azimuth, Math.Max(0.0, Math.Min(90.0, bearing.Height)), bearing.Height >= 0.0);
    }

    private sealed class SkyAnomalyInverted : TerraformingReloaded.Comets.CometSkyRules
    {
        public override double Anomaly(TerraformingReloaded.Comets.SkyOrbit orbit, double planetPeriodDays, double simulationTime) =>
            orbit.EpochDegrees + orbit.PeriodDays / planetPeriodDays * simulationTime;
    }

    private sealed class SightingTruncated : TerraformingReloaded.Comets.CometSkyRules
    {
        public override TerraformingReloaded.Comets.TelescopeAim Sighting(TerraformingReloaded.Comets.Bearing bearing) =>
            new TerraformingReloaded.Comets.TelescopeAim(Math.Floor(bearing.Azimuth / 5.0) * 5.0 % 360.0, Math.Max(0.0, Math.Min(90.0, Math.Floor((90.0 - bearing.Height) / 5.0) * 5.0)), bearing.Height > 0.0);
    }

    private sealed class SightingTenDegrees : TerraformingReloaded.Comets.CometSkyRules
    {
        public override TerraformingReloaded.Comets.TelescopeAim Sighting(TerraformingReloaded.Comets.Bearing bearing) =>
            new TerraformingReloaded.Comets.TelescopeAim(Math.Round(bearing.Azimuth / 10.0) * 10.0 % 360.0, Math.Max(0.0, Math.Min(90.0, Math.Round((90.0 - bearing.Height) / 10.0) * 10.0)), bearing.Height > 0.0);
    }

    private sealed class SightingHeightAsVertical : TerraformingReloaded.Comets.CometSkyRules
    {
        public override TerraformingReloaded.Comets.TelescopeAim Sighting(TerraformingReloaded.Comets.Bearing bearing)
        {
            TerraformingReloaded.Comets.TelescopeAim right = base.Sighting(bearing);
            return new TerraformingReloaded.Comets.TelescopeAim(right.Horizontal, 90.0 - right.Vertical, right.Reachable);
        }
    }

    private sealed class SightingNorthAt360 : TerraformingReloaded.Comets.CometSkyRules
    {
        public override TerraformingReloaded.Comets.TelescopeAim Sighting(TerraformingReloaded.Comets.Bearing bearing)
        {
            TerraformingReloaded.Comets.TelescopeAim right = base.Sighting(bearing);
            return new TerraformingReloaded.Comets.TelescopeAim(right.Horizontal == 0.0 && bearing.Azimuth > 180.0 ? 360.0 : right.Horizontal, right.Vertical, right.Reachable);
        }
    }

    private sealed class SightingBelowHorizon : TerraformingReloaded.Comets.CometSkyRules
    {
        public override TerraformingReloaded.Comets.TelescopeAim Sighting(TerraformingReloaded.Comets.Bearing bearing)
        {
            TerraformingReloaded.Comets.TelescopeAim right = base.Sighting(bearing);
            return new TerraformingReloaded.Comets.TelescopeAim(right.Horizontal, right.Vertical, true);
        }
    }

    private sealed class NearestFirstUp : TerraformingReloaded.Comets.CometSkyRules
    {
        public override int Nearest(TerraformingReloaded.Comets.SkyVector boresight, TerraformingReloaded.Comets.SkyVector[] directions) =>
            Array.FindIndex(directions, d => BearingOf(d).Height > 0.0);
    }

    private sealed class NearestBelowHorizon : TerraformingReloaded.Comets.CometSkyRules
    {
        public override int Nearest(TerraformingReloaded.Comets.SkyVector boresight, TerraformingReloaded.Comets.SkyVector[] directions)
        {
            int best = -1;
            double bestAngle = double.PositiveInfinity;
            for (int i = 0; i < directions.Length; i++)
            {
                double angle = TerraformingReloaded.Comets.SkyVector.AngleDegrees(boresight, directions[i]);
                if (angle < bestAngle)
                {
                    best = i;
                    bestAngle = angle;
                }
            }
            return best;
        }
    }

    private static int Judge(bool passed, string what)
    {
        Console.WriteLine((passed ? "checked: " : "FAILED:  ") + what);
        return passed ? 0 : 1;
    }

    /// <summary>
    /// A forced burn of a chamber holding <paramref name="propellant"/>. GasMixture.Combust is what
    /// Atmosphere.TryCombust runs once forced; TryCombust itself also records flame figures through
    /// the game's network manager, which cannot start outside Unity, so the mixture is burnt directly.
    /// </summary>
    private static Dictionary<Chemistry.GasType, double> Burn(double rate, params (Chemistry.GasType Type, double Moles)[] propellant)
    {
        GasMixture chamber = GasMixtureHelper.Create();
        TemperatureKelvin kelvin = new TemperatureKelvin(293.15);
        foreach ((Chemistry.GasType type, double moles) in propellant)
        {
            MoleQuantity quantity = new MoleQuantity(moles);
            chamber.Add(new Mole(type, quantity, IdealGas.Energy(kelvin, Mole.SpecificHeat(type), quantity)));
        }
        chamber.Combust(rate, out _, out _);
        Dictionary<Chemistry.GasType, double> left = new Dictionary<Chemistry.GasType, double>();
        foreach ((Chemistry.GasType type, double _) in propellant)
        {
            left[type] = chamber.GetMoleValue(type).Quantity.ToDouble();
        }
        return left;
    }

    private static MethodInfo TryCombustMethod()
    {
        return HarmonyLib.AccessTools.DeclaredMethod(typeof(Atmosphere), "TryCombust", new[] { typeof(double), typeof(bool) });
    }

    /// <summary>
    /// A method's instructions as the rule reads them, from the assembly file through Mono.Cecil:
    /// each opcode, a double constant as itself, and a call as the method it calls, resolved by its
    /// token in the same module one at a time. Anything else carries no operand.
    /// </summary>
    private static IList<KeyValuePair<OpCode, object>> CecilBody(MethodBase method)
    {
        string path = method.Module.FullyQualifiedName;
        if (!Modules.TryGetValue(path, out object read))
        {
            read = Mono.Cecil.ModuleDefinition.ReadModule(path);
            Modules[path] = read;
        }
        Mono.Cecil.MethodDefinition definition = ((Mono.Cecil.ModuleDefinition)read).LookupToken(method.MetadataToken) as Mono.Cecil.MethodDefinition;
        if (definition == null || !definition.HasBody)
        {
            throw new InvalidOperationException("Mono.Cecil did not find the body of " + method.DeclaringType + "." + method.Name);
        }
        Dictionary<short, OpCode> codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (OpCode)f.GetValue(null))
            .GroupBy(code => code.Value)
            .ToDictionary(g => g.Key, g => g.First());
        List<KeyValuePair<OpCode, object>> body = new List<KeyValuePair<OpCode, object>>();
        foreach (Mono.Cecil.Cil.Instruction instruction in definition.Body.Instructions)
        {
            object operand = null;
            if (instruction.Operand is double constant)
            {
                operand = constant;
            }
            else if (instruction.Operand is Mono.Cecil.MethodReference called)
            {
                try
                {
                    operand = method.Module.ResolveMethod(called.MetadataToken.ToInt32());
                }
                catch (Exception)
                {
                    // Not resolvable on this runtime, so not the call the rule looks for.
                }
            }
            body.Add(new KeyValuePair<OpCode, object>(codes[instruction.OpCode.Value], operand));
        }
        return body;
    }

    private static Assembly Resolve(object sender, ResolveEventArgs e)
    {
        string file = new AssemblyName(e.Name).Name + ".dll";
        foreach (string dir in _probe)
        {
            string path = Path.Combine(dir, file);
            if (File.Exists(path))
            {
                return Assembly.LoadFrom(path);
            }
        }
        return null;
    }
}
