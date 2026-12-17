using Content.Shared._RedStar.Anomaly; // RS14
using Content.Server.Anomaly.Components;
using Content.Server.Anomaly.Effects;
using Content.Shared.Anomaly;
using Content.Shared.Anomaly.Components;

namespace Content.Server.Anomaly;

/// <inheritdoc cref="AnomalyScannerSystem"/>
public sealed partial class ServerAnomalyScannerSystem : AnomalyScannerSystem
{
    [Dependency] private SecretDataAnomalySystem _secretData = default!;
    [Dependency] private ServerAnomalySystem _serverAnomaly = default!;

    public override void Initialize()
    {
        base.Initialize();

        Subs.BuiEvents<AnomalyScannerComponent>(
            AnomalyScannerUiKey.Key,
            subs => subs.Event<BoundUIOpenedEvent>(OnScannerUiOpened)
        );
    }

    /// <summary> Updates device with passed anomaly data. </summary>
    public void UpdateScannerWithNewAnomaly(EntityUid scanner, EntityUid anomaly, AnomalyScannerComponent? scannerComp = null, AnomalyComponent? anomalyComp = null)
    {
        if (!Resolve(scanner, ref scannerComp) || !Resolve(anomaly, ref anomalyComp))
            return;

        // RS14-start
        if (anomalyComp.Ending)
            return;
        // RS14-end
        scannerComp.ScannedAnomaly = anomaly;
        UpdateScannerUi(scanner, scannerComp);

        TryComp<AppearanceComponent>(scanner, out var appearanceComp);
        TryComp<SecretDataAnomalyComponent>(anomaly, out var secretDataComp);

        Appearance.SetData(scanner, AnomalyScannerVisuals.HasAnomaly, true, appearanceComp);

        var stability = _secretData.IsSecret(anomaly, AnomalySecretData.Stability, secretDataComp) && !scannerComp.IgnoreSecret
            ? AnomalyStabilityVisuals.Stable
            : _serverAnomaly.GetStabilityVisualOrStable((anomaly, anomalyComp));
        Appearance.SetData(scanner, AnomalyScannerVisuals.AnomalyStability, stability, appearanceComp);

        var severity = _secretData.IsSecret(anomaly, AnomalySecretData.Severity, secretDataComp) && !scannerComp.IgnoreSecret
            ? 0
            : anomalyComp.Severity;
        Appearance.SetData(scanner, AnomalyScannerVisuals.AnomalySeverity, severity, appearanceComp);
    }

    /// <summary> Update scanner interface. </summary>
    public void UpdateScannerUi(EntityUid uid, AnomalyScannerComponent? component = null)
    {
        if (!Resolve(uid, ref component))
            return;

        TimeSpan? nextPulse = null;
        if (TryComp<AnomalyComponent>(component.ScannedAnomaly, out var anomalyComponent))
            nextPulse = anomalyComponent.NextPulseTime;

        var state = new AnomalyScannerUserInterfaceState(_serverAnomaly.GetScannerMessage(component), nextPulse);
        // RS14-start
        if (component.ScannedAnomaly is { } target && anomalyComponent != null)
        {
            state.Gauges = _serverAnomaly.GetSymbiosisGauges(target, component);
            if (HasComp<SymbiosisComponent>(target) && HasComp<AnomalySupercriticalComponent>(target))
                state.NextPulseTime = null;
        }
        // RS14-end
        UI.SetUiState(uid, AnomalyScannerUiKey.Key, state);
    }

    /// <inheritdoc />
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var anomalyQuery = EntityQueryEnumerator<AnomalyComponent>();
        while (anomalyQuery.MoveNext(out var ent, out var anomaly))
        {
            var secondsUntilNextPulse = (anomaly.NextPulseTime - Timing.CurTime).TotalSeconds;
            UpdateScannerPulseTimers((ent, anomaly),  secondsUntilNextPulse);
        }
    }

    /// <inheritdoc />
    protected override void OnDoAfter(Entity<AnomalyScannerComponent> ent, ref ScannerDoAfterEvent args)
    {
        var target = args.Args.Target;
        if (args.Cancelled || args.Handled || target == null || !HasComp<AnomalyComponent>(target)) // RS14
            return;

        base.OnDoAfter(ent, ref args);

        UpdateScannerWithNewAnomaly(ent, target.Value, ent);
        // RS14-start
        if (HasComp<ElectricalStudyComponent>(target.Value) &&
            _serverAnomaly.GetSymbiosisGauges(target.Value, ent.Comp) != null)
        {
            var scan = new StudyScanEvent(args.User);
            RaiseLocalEvent(target.Value, ref scan);
        }
        // RS14-end
    }

    [SubscribeLocalEvent]
    private void OnScannerAnomalyHealthChanged(ref AnomalyHealthChangedEvent args)
    {
        // RS14-start
        // Natural decay fires every tick. Refresh only when the displayed reserve changes.
        if (TryComp<SymbiosisComponent>(args.Anomaly, out var link))
        {
            var percent = (int) MathF.Ceiling(args.Health * 100);
            // Include the resonant cutoff even when the rounded percentage stays the same.
            var halfUnits = (int) MathF.Ceiling(args.Health / link.PulseCost(true));
            if (link.LastPercent == percent && link.LastHalfUnits == halfUnits)
                return;

            link.LastPercent = percent;
            link.LastHalfUnits = halfUnits;
        }
        // RS14-end
        var query = EntityQueryEnumerator<AnomalyScannerComponent>();
        while (query.MoveNext(out var uid, out var component))
        {
            if (component.ScannedAnomaly != args.Anomaly)
                continue;

            UpdateScannerUi(uid, component);
        }
    }

    // RS14-start
    [SubscribeLocalEvent]
    private void OnStudyChanged(ref StudyChangedEvent args)
    {
        var scanners = EntityQueryEnumerator<AnomalyScannerComponent>();
        while (scanners.MoveNext(out var uid, out var scanner))
        {
            if (scanner.ScannedAnomaly == args.Patient)
                UpdateScannerUi(uid, scanner);
        }
    }
    // RS14-end

    private void OnScannerUiOpened(EntityUid uid, AnomalyScannerComponent component, BoundUIOpenedEvent args)
    {
        UpdateScannerUi(uid, component);
    }

    [SubscribeLocalEvent]
    private void OnScannerAnomalySeverityChanged(ref AnomalySeverityChangedEvent args)
    {
        var query = EntityQueryEnumerator<AnomalyScannerComponent>();
        while (query.MoveNext(out var uid, out var component))
        {
            if (component.ScannedAnomaly != args.Anomaly)
                continue;

            var severity = _secretData.IsSecret(args.Anomaly, AnomalySecretData.Severity) && !component.IgnoreSecret ? 0 : args.Severity;

            UpdateScannerUi(uid, component);
            Appearance.SetData(uid, AnomalyScannerVisuals.AnomalySeverity, severity);
        }
    }

    [SubscribeLocalEvent]
    private void OnScannerAnomalyStabilityChanged(ref AnomalyStabilityChangedEvent args)
    {
        var query = EntityQueryEnumerator<AnomalyScannerComponent>();
        while (query.MoveNext(out var uid, out var component))
        {
            if (component.ScannedAnomaly != args.Anomaly)
                continue;

            var stability = _secretData.IsSecret(args.Anomaly, AnomalySecretData.Stability) && !component.IgnoreSecret
                ? AnomalyStabilityVisuals.Stable
                : _serverAnomaly.GetStabilityVisualOrStable(args.Anomaly);

            UpdateScannerUi(uid, component);
            Appearance.SetData(uid, AnomalyScannerVisuals.AnomalyStability, stability);
        }
    }

    [SubscribeLocalEvent]
    private void OnScannerAnomalyBehaviorChanged(ref AnomalyBehaviorChangedEvent args)
    {
        var query = EntityQueryEnumerator<AnomalyScannerComponent>();
        while (query.MoveNext(out var uid, out var component))
        {
            if (component.ScannedAnomaly != args.Anomaly)
                continue;

            UpdateScannerUi(uid, component);
            // If a field becomes secret, we want to set it to 0 or stable
            // If a field becomes visible, we need to set it to the correct value, so we need to get the AnomalyComponent
            if (!TryComp<AnomalyComponent>(args.Anomaly, out var anomalyComp))
                return;

            TryComp<AppearanceComponent>(uid, out var appearanceComp);
            TryComp<SecretDataAnomalyComponent>(args.Anomaly, out var secretDataComp);

            var severity = _secretData.IsSecret(args.Anomaly, AnomalySecretData.Severity, secretDataComp) && !component.IgnoreSecret
                ? 0
                : anomalyComp.Severity;
            Appearance.SetData(uid, AnomalyScannerVisuals.AnomalySeverity, severity, appearanceComp);

            var stability = _secretData.IsSecret(args.Anomaly, AnomalySecretData.Stability, secretDataComp) && !component.IgnoreSecret
                ? AnomalyStabilityVisuals.Stable
                : _serverAnomaly.GetStabilityVisualOrStable((args.Anomaly, anomalyComp));
            Appearance.SetData(uid, AnomalyScannerVisuals.AnomalyStability, stability, appearanceComp);
        }
    }

    private void UpdateScannerPulseTimers(Entity<AnomalyComponent> anomalyEnt, double secondsUntilNextPulse)
    {
        if (secondsUntilNextPulse > 5)
            return;

        var rounded = Math.Max(0, (int)Math.Ceiling(secondsUntilNextPulse));

        var scannerQuery = EntityQueryEnumerator<AnomalyScannerComponent>();
        while (scannerQuery.MoveNext(out var scannerUid, out var scanner))
        {
            if (scanner.ScannedAnomaly != anomalyEnt)
                continue;

            Appearance.SetData(scannerUid, AnomalyScannerVisuals.AnomalyNextPulse, rounded);
        }
    }
}
