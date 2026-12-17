// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Damage.Prototypes;
using Content.Shared.FixedPoint;
using Content.IntegrationTests.Fixtures;
using Content.Server.Anomaly;
using Content.Server.Anomaly.Effects;
using Content.Shared.Power.EntitySystems;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Anomaly.Components;
using Content.Server.Atmos.Components;
using Content.Server.Body.Components;
using Content.Server.Cloning;
using Content.Server.Mind;
using Content.Shared._RedStar.Anomaly;
using Content.Shared.Actions;
using Content.Shared.Anomaly;
using Content.Shared.Anomaly.Components;
using Content.Shared.Anomaly.Effects.Components;
using Content.Shared.Body;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Lathe.Prototypes;
using Content.Shared.Research.Prototypes;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Temperature.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._RedStar;

public sealed class AnomalySymbiosisTest : GameTest
{
    private static readonly ProtoId<TechnologyPrototype> Technology = "AnomalySymbiosis";
    private static readonly ProtoId<LatheRecipePackPrototype> Equipment = "ScienceEquipment";

    private EntityUid Patient()
    {
        var patient = SSpawnAtPosition("MobHuman", TestMap!.GridCoords);
        var minds = Server.System<MindSystem>();
        minds.TransferTo(minds.CreateMind(null), patient);
        return patient;
    }

    private EntityUid Hold(EntityUid user, string id)
    {
        var item = SSpawn(id);
        Assert.That(Server.System<SharedHandsSystem>().TryPickup(user, item), Is.True);
        return item;
    }

    private bool Implant(EntityUid patient, EntityUid doctor, EntityUid core)
    {
        var head = Server.System<BodySystem>().GetOrgan(patient, "Head")!.Value;
        return new ImplantAnomalyCoreEffect().Apply(head, doctor, core, null, SEntMan);
    }

    [TestPrototypes]
    private const string StudyPrototypes = @"
- type: entity
  parent: TeslaCoil
  id: SymbiosisTestCoil
  components:
  - type: LightningTarget
    hitProbability: 1
    priority: 100
    damageFromLightning: 0
";

    [Test]
    public async Task ElectricalStudyConsentAndWithdrawal()
    {
        var map = await CreateTestMap();
        EntityUid patient = default;
        await Server.WaitAssertion(() =>
        {
            patient = Patient();
            var doctor = SSpawnAtPosition("MobHuman", map.GridCoords);
            Assert.That(Implant(patient, doctor, Hold(doctor, "AnomalyCoreElectricity")));
            var study = SComp<ElectricalStudyComponent>(patient);
            Assert.That(study.Action, Is.Not.Null);
            void Consent(EntityUid user) =>
                SEntMan.EventBus.RaiseLocalEvent(patient, new ElectricalStudyEvent { Performer = user });
            Consent(doctor);
            Assert.That(study.Phase, Is.EqualTo(StudyPhase.Idle));
            Consent(patient);
            var exam = new SymbiosisExamEvent(patient);
            SEntMan.EventBus.RaiseLocalEvent(patient, ref exam);
            Assert.That(study.Phase, Is.EqualTo(StudyPhase.Baseline));
            Consent(patient);
            Assert.That(study.Action, Is.Null);
            Consent(patient);
            Assert.That(study.Phase, Is.EqualTo(StudyPhase.Withdrawn));
            Assert.That(SComp<AnomalyComponent>(patient).Health, Is.EqualTo(1f));
            Server.System<ServerAnomalySystem>().EndAnomaly(patient);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ElectricalStudyComponent>(patient), Is.False);
            Assert.That(SEntMan.EntityQuery<AnomalyCoreComponent>().Single().IsDecayed);
        });
    }

    [Test]
    public async Task ElectricalStudyRequiresCompletedInstrumentScans()
    {
        var map = await CreateTestMap();
        EntityUid patient = default, scientist = default, doctor = default;
        await Server.WaitAssertion(() =>
        {
            patient = Patient();
            doctor = SSpawnAtPosition("MobHuman", map.GridCoords);
            scientist = SSpawnAtPosition("MobHuman", map.GridCoords);
            foreach (var uid in new[] { patient, doctor, scientist })
            {
                SEntMan.RemoveComponent<BarotraumaComponent>(uid);
                SEntMan.RemoveComponent<RespiratorComponent>(uid);
                SEntMan.RemoveComponent<TemperatureDamageComponent>(uid);
            }
            Assert.That(Implant(patient, doctor, Hold(doctor, "AnomalyCoreElectricity")));
            SEntMan.EventBus.RaiseLocalEvent(patient, new ElectricalStudyEvent { Performer = patient });
            // This case requires uninterrupted DoAfters. A passive shock can drop either tool
            // or raise damage above the baseline while the scanner is running.
            SComp<ElectricityAnomalyComponent>(patient).PassiveElectrocutionChance = 0f;
        });
        // The surgeon's active hand is freed when the consumed core is deleted.
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            var analyzer = Hold(doctor, "HandheldHealthAnalyzer");
            var use = new AfterInteractEvent(doctor, analyzer, patient, map.GridCoords, true);
            SEntMan.EventBus.RaiseLocalEvent(analyzer, use);
            Assert.That(SComp<ElectricalStudyComponent>(patient).Phase, Is.EqualTo(StudyPhase.Baseline));
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            var study = SComp<ElectricalStudyComponent>(patient);
            Assert.That(study.Phase, Is.EqualTo(StudyPhase.Control));
            var coil = SSpawnAtPosition("SymbiosisTestCoil", map.GridCoords);
            Server.System<SharedBatterySystem>().SetCharge(coil, 0f);
            var anomaly = SComp<AnomalyComponent>(patient);
            Server.System<ServerAnomalySystem>().ChangeAnomalySeverity(patient, 0.2f - anomaly.Severity);
            var scanner = Hold(scientist, "AnomalyScanner");
            var use = new AfterInteractEvent(scientist, scanner, patient, map.GridCoords, true);
            SEntMan.EventBus.RaiseLocalEvent(scanner, use);
            Assert.That(study.Observer, Is.Null);
        });
        await RunSeconds(6);
        await Server.WaitAssertion(() =>
            Assert.That(SComp<ElectricalStudyComponent>(patient).Observer, Is.EqualTo(scientist)));
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task ElectricalRecordingDoesNotChangePulse(bool resonant, bool record)
    {
        var map = await CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var patient = Patient();
            var doctor = SSpawnAtPosition("MobHuman", map.GridCoords);
            var coil = SSpawnAtPosition("SymbiosisTestCoil", map.GridCoords);
            Assert.That(Implant(patient, doctor, Hold(doctor, "AnomalyCoreElectricity")));
            var study = SComp<ElectricalStudyComponent>(patient);
            var anomaly = SComp<AnomalyComponent>(patient);
            var system = Server.System<ServerAnomalySystem>();
            system.ChangeAnomalySeverity(patient, (resonant ? 0.5f : 0.2f) - anomaly.Severity);
            system.ChangeAnomalyStability(patient, 0.4f - anomaly.Stability);
            var battery = Server.System<SharedBatterySystem>();
            battery.SetCharge(coil, 0f);

            // Isolate each measurement at full reserve. The sequence is tested separately.
            if (record)
            {
                study.Phase = resonant ? StudyPhase.Trial : StudyPhase.Control;
                study.Coil = coil;
                var scan = new StudyScanEvent(doctor);
                SEntMan.EventBus.RaiseLocalEvent(patient, ref scan);
            }

            Assert.That(anomaly.Health, Is.EqualTo(1f));
            SEntMan.EventBus.RaiseLocalEvent(patient, new ActionAnomalyPulseEvent { Performer = patient });
            var after = battery.GetCharge(coil);
            Assert.That(after.Charge, Is.EqualTo(after.MaxCharge));
            Assert.That(anomaly.Health, Is.EqualTo(resonant ? 0.9375f : 0.875f));
            Assert.That((resonant ? study.Trial : study.Control).HasValue, Is.EqualTo(record));
        });
    }

    [Test]
    public async Task ElectricalStudyMeasuresOnlyPaidManualPulses()
    {
        var map = await CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var patient = Patient();
            var doctor = SSpawnAtPosition("MobHuman", map.GridCoords);
            var scientist = SSpawnAtPosition("MobHuman", map.GridCoords);
            var coil = SSpawnAtPosition("SymbiosisTestCoil", map.GridCoords);
            Assert.That(Implant(patient, doctor, Hold(doctor, "AnomalyCoreElectricity")));
            var study = SComp<ElectricalStudyComponent>(patient);
            var anomaly = SComp<AnomalyComponent>(patient);
            var system = Server.System<ServerAnomalySystem>();
            var battery = Server.System<SharedBatterySystem>();
            var scan = new StudyScanEvent(scientist);
            var exam = new SymbiosisExamEvent(doctor);
            void Tune(float severity)
            {
                system.ChangeAnomalySeverity(patient, severity - anomaly.Severity);
                system.ChangeAnomalyStability(patient, 0.4f - anomaly.Stability);
                battery.SetCharge(coil, 0f);
            }

            void Pulse() => SEntMan.EventBus.RaiseLocalEvent(patient,
                new ActionAnomalyPulseEvent { Performer = patient });

            SEntMan.EventBus.RaiseLocalEvent(patient, new ElectricalStudyEvent { Performer = patient });
            SEntMan.EventBus.RaiseLocalEvent(patient, ref exam);
            Tune(0.5f);
            SEntMan.EventBus.RaiseLocalEvent(patient, ref scan);
            Assert.That(study.Observer, Is.Null);
            Tune(0.2f);
            battery.SetCharge(coil, battery.GetCharge(coil).MaxCharge);
            SEntMan.EventBus.RaiseLocalEvent(patient, ref scan);
            Assert.That(study.Observer, Is.Null);
            Tune(0.2f);
            SEntMan.EventBus.RaiseLocalEvent(patient, ref scan);
            Assert.That(study.Coil, Is.EqualTo(coil));
            Assert.That(study.Observer, Is.EqualTo(scientist));
            var extra = SSpawnAtPosition("SymbiosisTestCoil", map.GridCoords);
            SEntMan.EventBus.RaiseLocalEvent(patient, ref scan);
            Assert.That(study.Observer, Is.Null, "An ambiguous scan must clear the ready indicator");
            SEntMan.DeleteEntity(extra);
            SEntMan.EventBus.RaiseLocalEvent(patient, ref scan);
            Assert.That(study.Observer, Is.EqualTo(scientist));
            system.DoAnomalyPulse(patient);
            Assert.That(study.Control, Is.Null);
            Tune(0.2f);
            Pulse();
            Assert.That(study.Phase, Is.EqualTo(StudyPhase.Checkup));
            Assert.That(study.Control?.Cost, Is.EqualTo(0.125f));
            Assert.That(study.Control?.Joules, Is.GreaterThan(0f));
            Assert.That(study.Control?.Joules, Is.EqualTo(battery.GetCharge(coil).Charge));
            SEntMan.EventBus.RaiseLocalEvent(patient, ref scan);
            Assert.That(study.Observer, Is.Null);
            var damage = Server.System<DamageableSystem>();
            var slash = SProtoMan.Index<DamageTypePrototype>("Slash");
            damage.TryChangeDamage(patient, new DamageSpecifier(slash, FixedPoint2.New(5)));
            SEntMan.EventBus.RaiseLocalEvent(patient, ref exam);
            Assert.That(study.Worsened, Is.True);
            Assert.That(study.Phase, Is.EqualTo(StudyPhase.Checkup));
            damage.TryChangeDamage(patient, new DamageSpecifier(slash, FixedPoint2.New(-10)));
            SEntMan.EventBus.RaiseLocalEvent(patient, ref exam);
            Tune(0.5f);
            SEntMan.EventBus.RaiseLocalEvent(patient, ref scan);
            Pulse();
            Assert.That(study.Trial?.Cost, Is.EqualTo(0.0625f));
            Assert.That(study.Trial?.Number, Is.EqualTo(3));
            Assert.That(anomaly.Health, Is.EqualTo(0.6875f));
            Assert.That(study.Phase, Is.EqualTo(StudyPhase.FinalExam));
            SEntMan.EventBus.RaiseLocalEvent(patient, ref exam);
            Assert.That(study.Phase, Is.EqualTo(StudyPhase.Complete));
            SEntMan.EventBus.RaiseLocalEvent(patient, ref scan);
            Assert.That(study.Observer, Is.Null);
        });
    }

    [Test]
    public async Task InductionAndSuppression()
    {
        await CreateTestMap();
        EntityUid patient = default;
        await Server.WaitAssertion(() =>
        {
            patient = Patient();
            var device = Hold(patient, "SymbiosisInducer");
            var use = new UseInHandEvent(patient);
            SEntMan.EventBus.RaiseLocalEvent(device, use);
            Assert.That(use.Handled);
            Assert.That(SComp<SymbiosisComponent>(patient).Implanted, Is.False);
            Assert.That(Server.System<ServerAnomalySystem>().GetAnomalyPointValue(patient), Is.Zero);
            Assert.That(SEntMan.HasComponent<ActionGrantComponent>(patient));

            for (var i = 0; i < 4; i++)
            {
                var suppress = new DampenSymbiosisEvent { Performer = patient };
                SEntMan.EventBus.RaiseLocalEvent(patient, suppress);
                Assert.That(suppress.Handled);
            }
        });
        await RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<AnomalyComponent>(patient), Is.False);
            Assert.That(SEntMan.HasComponent<InnerBodyAnomalyComponent>(patient), Is.False);
            Assert.That(SEntMan.HasComponent<SymbiosisComponent>(patient), Is.False);
            Assert.That(SEntMan.HasComponent<ActionGrantComponent>(patient), Is.False);
            Assert.That(SEntMan.EntityQuery<AnomalyCoreComponent>(), Is.Empty);
        });
    }

    [TestCase(false, false, 0.25f)]
    [TestCase(false, true, 0.125f)]
    [TestCase(true, false, 0.125f)]
    [TestCase(true, true, 0.0625f)]
    public async Task PulseCostBySource(bool implanted, bool resonant, float cost)
    {
        await CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var patient = Patient();
            if (implanted)
            {
                var doctor = SSpawnAtPosition("MobHuman", TestMap!.GridCoords);
                Assert.That(Implant(patient, doctor, Hold(doctor, "AnomalyCoreElectricity")));
            }
            else
            {
                var device = Hold(patient, "SymbiosisInducer");
                SEntMan.EventBus.RaiseLocalEvent(device, new UseInHandEvent(patient));
            }

            var system = Server.System<ServerAnomalySystem>();
            var anomaly = SComp<AnomalyComponent>(patient);
            system.ChangeAnomalySeverity(patient, (resonant ? 0.5f : 0.2f) - anomaly.Severity);
            system.ChangeAnomalyStability(patient, 0.4f - anomaly.Stability);
            var before = anomaly.Health;
            system.DoAnomalyPulse(patient);
            var link = SComp<SymbiosisComponent>(patient);
            Assert.That(link.Implanted, Is.EqualTo(implanted));
            Assert.That(link.PulseCount, Is.EqualTo(1));
            Assert.That(link.LastCost, Is.EqualTo(cost));
            Assert.That(anomaly.Health, Is.EqualTo(before - cost));
        });
    }

    [Test]
    public async Task ScannerDoesNotExposeHiddenReadings()
    {
        var map = await CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var patient = Patient();
            var doctor = SSpawnAtPosition("MobHuman", map.GridCoords);
            Assert.That(Implant(patient, doctor, Hold(doctor, "AnomalyCoreElectricity")));
            var system = Server.System<ServerAnomalySystem>();
            var scanner = SSpawn("AnomalyScanner");
            var component = SComp<AnomalyScannerComponent>(scanner);
            var scans = Server.System<ServerAnomalyScannerSystem>();
            scans.UpdateScannerWithNewAnomaly(scanner, patient);
            var readings = system.GetSymbiosisGauges(patient, component);
            Assert.That(readings, Is.Not.Null);
            Assert.That(readings!.Reserve, Is.EqualTo(SComp<AnomalyComponent>(patient).Health));
            var title = Server.ResolveDependency<ILocalizationManager>().GetString("symbiosis-readout");
            Assert.That(system.GetScannerMessage(component).ToString(), Does.Contain(title));
            SEntMan.EnsureComponent<SecretDataAnomalyComponent>(patient);
            Server.System<Content.Server.Anomaly.Effects.SecretDataAnomalySystem>().RandomizeSecret(patient, 100);
            Assert.That(system.GetSymbiosisGauges(patient, component), Is.Null);
            Assert.That(system.GetScannerMessage(component).ToString(), Does.Not.Contain(title));
            var ordinary = SSpawnAtPosition("AnomalyElectricity", map.GridCoords);
            scans.UpdateScannerWithNewAnomaly(scanner, ordinary);
            Assert.That(system.GetSymbiosisGauges(ordinary, component), Is.Null);
            Assert.That(system.GetScannerMessage(component).ToString(), Does.Not.Contain(title));
        });
    }

    [Test]
    public async Task ScannerForecastAndPulseHistory()
    {
        await CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var patient = Patient();
            var doctor = SSpawnAtPosition("MobHuman", TestMap!.GridCoords);
            Assert.That(Implant(patient, doctor, Hold(doctor, "AnomalyCoreElectricity")));
            var system = Server.System<ServerAnomalySystem>();
            var anomaly = SComp<AnomalyComponent>(patient);
            var scanner = SSpawn("AnomalyScanner");
            Server.System<ServerAnomalyScannerSystem>().UpdateScannerWithNewAnomaly(scanner, patient);
            var loc = Server.ResolveDependency<ILocalizationManager>();
            string Read() => system.GetScannerMessage(SComp<AnomalyScannerComponent>(scanner)).ToString();

            system.ChangeAnomalySeverity(patient, 0.5f - anomaly.Severity);
            system.ChangeAnomalyStability(patient, 0.4f - anomaly.Stability);
            Assert.That(Read(), Does.Contain(loc.GetString("symbiosis-profile-electricity")));
            Assert.That(Read(), Does.Contain(loc.GetString("symbiosis-aligned", ("cost", 6.25f.ToString("0.##")))));
            system.ChangeAnomalyStability(patient, 0.537f - anomaly.Stability);
            Assert.That(Read(), Does.Contain(loc.GetString("symbiosis-instability", ("instability", 53.7f.ToString("0.#")))));
            system.ChangeAnomalyStability(patient, 0.4f - anomaly.Stability);
            system.DoAnomalyPulse(patient);
            system.ChangeAnomalySeverity(patient, 0.2f - anomaly.Severity);
            Assert.That(Read(), Does.Contain(loc.GetString("symbiosis-previous", ("number", 1), ("cost", 6.25f.ToString("0.##")))));
            Assert.That(Read(), Does.Contain(loc.GetString("symbiosis-tune", ("cost", 12.5f.ToString("0.##")))));

            system.ChangeAnomalyHealth(patient, 0.125f - anomaly.Health);
            Assert.That(Read(), Does.Contain(loc.GetString("symbiosis-final")));
            system.ChangeAnomalySeverity(patient, 0.99f - anomaly.Severity);
            system.ChangeAnomalyStability(patient, 1f);
            Assert.That(Read(), Does.Contain(loc.GetString("symbiosis-collapse-risk")));
            Assert.That(Read(), Does.Not.Contain(loc.GetString("symbiosis-final")));
            system.DoAnomalyPulse(patient);
            Assert.That(Read(), Does.Contain(loc.GetString("symbiosis-collapsing")));
            Assert.That(anomaly.Health, Is.EqualTo(0.125f));
        });
    }

    [TestCase("decay")]
    [TestCase("brain")]
    [TestCase("head")]
    [TestCase("death")]
    [TestCase("collapse")]
    public async Task CoreIsSpentOnce(string exit)
    {
        await CreateTestMap();
        EntityUid patient = default;
        EntityUid scanner = default;
        await Server.WaitAssertion(() =>
        {
            patient = Patient();
            var doctor = SSpawnAtPosition("MobHuman", TestMap!.GridCoords);
            var core = Hold(doctor, "AnomalyCoreElectricity");
            Assert.That(Implant(patient, doctor, core));
            Assert.That(Implant(patient, doctor, core), Is.False);
            var anomaly = Server.System<ServerAnomalySystem>();
            var comp = SComp<AnomalyComponent>(patient);
            scanner = SSpawn("AnomalyScanner");
            Server.System<ServerAnomalyScannerSystem>().UpdateScannerWithNewAnomaly(scanner, patient);
            Assert.That(SComp<AnomalyScannerComponent>(scanner).ScannedAnomaly, Is.EqualTo(patient));
            anomaly.ChangeAnomalySeverity(patient, 0.5f - comp.Severity);
            anomaly.ChangeAnomalyStability(patient, 0.4f - comp.Stability);
            var pulse = new ActionAnomalyPulseEvent { Performer = patient };
            SEntMan.EventBus.RaiseLocalEvent(patient, pulse);
            Assert.That(pulse.Handled);
            Assert.That(comp.Health, Is.EqualTo(0.9375f));

            switch (exit)
            {
                case "decay":
                    anomaly.ChangeAnomalyHealth(patient, -comp.Health);
                    anomaly.EndAnomaly(patient, comp);
                    break;
                case "head":
                case "brain":
                    var body = Server.System<BodySystem>();
                    Assert.That(body.RemoveOrgan(patient, body.GetOrgan(patient, exit == "brain" ? "Brain" : "Head")!.Value));
                    break;
                case "death":
                    var mobs = Server.System<MobStateSystem>();
                    mobs.ChangeMobState(patient, MobState.Dead);
                    mobs.ChangeMobState(patient, MobState.Alive);
                    break;
                case "collapse":
                    anomaly.ChangeAnomalySeverity(patient, 1f);
                    anomaly.DoAnomalySupercriticalEvent(patient);
                    break;
            }
        });
        await RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<AnomalyScannerComponent>(scanner).ScannedAnomaly, Is.Null);
            Assert.That(SEntMan.HasComponent<AnomalyComponent>(patient), Is.False);
            Assert.That(SEntMan.HasComponent<SymbiosisComponent>(patient), Is.False);
            Assert.That(SEntMan.EntityQuery<AnomalyCoreComponent>().Single().IsDecayed);
            Assert.That(SEntMan.EntityQuery<MetaDataComponent>().Count(meta =>
                meta.EntityPrototype?.ID == "AnomalyCoreElectricityInert"), Is.EqualTo(1));
            if (exit == "collapse")
                Assert.That(SEntMan.EntityExists(patient), Is.False);
        });
    }

    [Test]
    public async Task DeletingHostDoesNotDropCore()
    {
        await CreateTestMap();
        EntityUid patient = default;
        await Server.WaitAssertion(() =>
        {
            patient = Patient();
            var doctor = SSpawnAtPosition("MobHuman", TestMap!.GridCoords);
            Assert.That(Implant(patient, doctor, Hold(doctor, "AnomalyCoreElectricity")));
        });
        await RunTicksSync(2);
        await Server.WaitAssertion(() => SEntMan.DeleteEntity(patient));
        await RunTicksSync(2);
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityQuery<AnomalyCoreComponent>(), Is.Empty));
    }

    [TestCase("AnomalyCoreElectricityInert")]
    [TestCase("AnomalyCoreSanta")]
    [TestCase("Pen")]
    public async Task RefuseInvalidSource(string id)
    {
        await CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var patient = Patient();
            var doctor = SSpawnAtPosition("MobHuman", TestMap!.GridCoords);
            var item = Hold(doctor, id);
            Assert.That(Implant(patient, doctor, item), Is.False);
            Assert.That(SEntMan.IsQueuedForDeletion(item), Is.False);
            Assert.That(SEntMan.HasComponent<AnomalyComponent>(patient), Is.False);
        });
    }

    [Test]
    public async Task ParticleAndAutomaticPulse()
    {
        await CreateTestMap();
        EntityUid patient = default;
        float severity = 0;
        float untilPulse = 0;
        await Server.WaitAssertion(() =>
        {
            patient = Patient();
            var doctor = SSpawnAtPosition("MobHuman", TestMap!.GridCoords);
            Assert.That(Implant(patient, doctor, Hold(doctor, "AnomalyCoreBluespace")));
            SEntMan.RemoveComponent<BarotraumaComponent>(patient);
            SEntMan.RemoveComponent<RespiratorComponent>(patient);
            SEntMan.RemoveComponent<TemperatureDamageComponent>(patient);
            SEntMan.DeleteEntity(doctor);
            var anomaly = SComp<AnomalyComponent>(patient);
            severity = anomaly.Severity;
            SSpawnAtPosition($"AnomalousParticle{anomaly.SeverityParticleType}", TestMap.GridCoords);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            var anomaly = SComp<AnomalyComponent>(patient);
            Assert.That(anomaly.Severity, Is.GreaterThan(severity));
            untilPulse = (float) (anomaly.NextPulseTime - Server.Timing.CurTime).TotalSeconds;
        });
        await RunSeconds(untilPulse + 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<AnomalyComponent>(patient).Health, Is.LessThan(1f));
            SEntMan.DeleteEntity(patient);
            Assert.That(SEntMan.EntityQuery<AnomalyCoreComponent>(), Is.Empty);
        });
    }

    [TestCase("AnomalyCoreGravity")]
    [TestCase("AnomalyCoreIce")]
    [TestCase("AnomalyCorePyroclastic")]
    public async Task ReuseBodyAfterTermination(string id)
    {
        await CreateTestMap();
        EntityUid patient = default;
        await Server.WaitAssertion(() =>
        {
            patient = Patient();
            var doctor = SSpawnAtPosition("MobHuman", TestMap!.GridCoords);
            Assert.That(Implant(patient, doctor, Hold(doctor, id)));
            Server.System<ServerAnomalySystem>().EndAnomaly(patient);
        });
        await RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            var doctor = SSpawnAtPosition("MobHuman", TestMap!.GridCoords);
            Assert.That(Implant(patient, doctor, Hold(doctor, "AnomalyCoreElectricity")));
            Assert.That(SComp<AnomalyComponent>(patient).CorePrototype?.Id, Is.EqualTo("AnomalyCoreElectricity"));
        });
    }

    [Test]
    public async Task MapTransferAndCloning()
    {
        await CreateTestMap();
        var destination = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var patient = Patient();
            var doctor = SSpawnAtPosition("MobHuman", TestMap!.GridCoords);
            Assert.That(Implant(patient, doctor, Hold(doctor, "AnomalyCoreElectricity")));
            var action = SComp<SymbiosisComponent>(patient).DampenAction;
            Assert.That(action, Is.Not.Null);
            var transform = Server.System<SharedTransformSystem>();
            transform.SetCoordinates(patient, destination.GridCoords);
            Assert.That(SComp<SymbiosisComponent>(patient).DampenAction, Is.EqualTo(action));
            Assert.That(Server.System<CloningSystem>().TryCloning(patient,
                transform.GetMapCoordinates(patient), "CloningPod", out var clone));
            Assert.That(SEntMan.HasComponent<SymbiosisComponent>(clone), Is.False);
            Assert.That(SEntMan.HasComponent<AnomalyComponent>(clone), Is.False);
            Assert.That(SEntMan.HasComponent<InnerBodyAnomalyComponent>(clone), Is.False);
            Assert.That(SEntMan.HasComponent<ActionGrantComponent>(clone), Is.False);
            Assert.That(SEntMan.HasComponent<AnomalyComponent>(patient));
        });
    }

    [Test]
    public async Task ResearchAndVessel()
    {
        var map = await CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var technology = Server.ProtoMan.Index(Technology);
            var pack = Server.ProtoMan.Index(Equipment);
            Assert.That(technology.RecipeUnlocks.Contains("SymbiosisInducer"));
            Assert.That(pack.Recipes.Contains("SymbiosisInducer"));
            var vessel = SSpawnAtPosition("MachineAnomalyVessel", map.GridCoords);
            var scanner = SSpawn("AnomalyScanner");
            var scanners = Server.System<ServerAnomalyScannerSystem>();
            var doctor = SSpawnAtPosition("MobHuman", map.GridCoords);
            var induced = Patient();
            var device = Hold(induced, "SymbiosisInducer");
            SEntMan.EventBus.RaiseLocalEvent(device, new UseInHandEvent(induced));
            scanners.UpdateScannerWithNewAnomaly(scanner, induced);
            SEntMan.EventBus.RaiseLocalEvent(vessel, new InteractUsingEvent(doctor, scanner, vessel, map.GridCoords));
            Assert.That(SComp<AnomalyVesselComponent>(vessel).Anomaly, Is.Null);

            var patient = Patient();
            Assert.That(Implant(patient, doctor, Hold(doctor, "AnomalyCoreElectricity")));
            scanners.UpdateScannerWithNewAnomaly(scanner, patient);
            SEntMan.EventBus.RaiseLocalEvent(vessel, new InteractUsingEvent(doctor, scanner, vessel, map.GridCoords));
            Assert.That(SComp<AnomalyVesselComponent>(vessel).Anomaly, Is.EqualTo(patient));
            Server.System<ServerAnomalySystem>().EndAnomaly(patient);
            Assert.That(SComp<AnomalyVesselComponent>(vessel).Anomaly, Is.Null);
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task OrdinaryPulseDoesNotSpendSymbiosisReserve(bool trap)
    {
        var map = await CreateTestMap();
        EntityUid target = default;
        await Server.WaitAssertion(() =>
        {
            target = trap ? Patient() : SSpawnAtPosition("AnomalyElectricity", map.GridCoords);
            if (trap)
                SSpawnAtPosition("AnomalyTrapElectricity", map.GridCoords);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<InnerBodyAnomalyComponent>(target), Is.EqualTo(trap));
            Assert.That(SEntMan.HasComponent<SymbiosisComponent>(target), Is.False);
            var component = SComp<AnomalyComponent>(target);
            var before = component.Health;
            Server.System<ServerAnomalySystem>().DoAnomalyPulse(target, component);
            Assert.That(SEntMan.HasComponent<AnomalyPulsingComponent>(target));
            Assert.That(component.Health, Is.EqualTo(before));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task OrdinaryAnomalyCoreRegression(bool collapse)
    {
        var map = await CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var ordinary = SSpawnAtPosition("AnomalyElectricity", map.GridCoords);
            var anomalies = Server.System<ServerAnomalySystem>();
            anomalies.EndAnomaly(ordinary, supercritical: collapse);
            anomalies.EndAnomaly(ordinary, supercritical: collapse);
            Assert.That(SEntMan.EntityQuery<AnomalyCoreComponent>().Single().IsDecayed, Is.EqualTo(!collapse));
        });
    }
}
