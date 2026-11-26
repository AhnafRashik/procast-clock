using System.Text.Json;
using ProCastClock.Core.Engine;
using ProCastClock.Core.Persistence;
using ProCastClock.Core.Settings;
using static ProCastClock.Core.Tests.TestUtil;

namespace ProCastClock.Core.Tests;

/// <summary>Test 8.</summary>
public sealed class PersistenceTests : IDisposable
{
    private readonly string _dir = NewTempDir();

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static EngineState Sample(long focus = 4_000_000)
    {
        var s = Defaults();
        var st = EngineState.CreateFresh("2026-11-26", s);
        st.Mode = EngineMode.ProcrastinationActive;
        st.LastActiveMode = ActiveMode.Procrastination;
        st.FocusRemainingMs = focus;
        st.ProcrastinationRemainingMs = 1_234_567;
        st.FocusOvertimeMs = 11;
        st.ProcrastinationDebtMs = 22;
        st.SwitchCount = 9;
        st.ContinuousFocusMs = 33;
        st.Outcome = DayOutcome.Loss;
        st.WasReset = true;
        st.SavedAtUtc = new DateTime(2026, 11, 26, 6, 7, 8, 9, DateTimeKind.Utc);
        return st;
    }

    private static void AssertSame(EngineState a, EngineState b)
    {
        Assert.Equal(JsonSerializer.Serialize(a, JsonStateStore.Options), JsonSerializer.Serialize(b, JsonStateStore.Options));
    }

    [Fact]
    public void Round_trips_exactly()
    {
        var store = new JsonStateStore(_dir);
        var st = Sample();
        store.Save(st);
        var r = store.Load();
        Assert.Equal(StateLoadSource.Primary, r.Source);
        AssertSame(st, r.State!);
        Assert.Equal(st.SavedAtUtc, r.State!.SavedAtUtc);
        Assert.Equal(DateTimeKind.Utc, r.State.SavedAtUtc.Kind);
    }

    [Fact]
    public void Uses_the_documented_snake_case_field_names_and_values()
    {
        var store = new JsonStateStore(_dir);
        store.Save(Sample());
        using var doc = JsonDocument.Parse(File.ReadAllBytes(store.FilePath));
        var root = doc.RootElement;
        string[] fields =
        [
            "schema_version", "day_key", "mode", "last_active_mode", "focus_remaining_ms",
            "procrastination_remaining_ms", "focus_overtime_ms", "procrastination_debt_ms", "switch_count",
            "continuous_focus_ms", "outcome", "was_reset", "saved_at_utc",
        ];
        foreach (var f in fields) Assert.True(root.TryGetProperty(f, out _), $"missing {f}");
        Assert.Equal(fields.Length, root.EnumerateObject().Count());
        Assert.Equal("PROCRASTINATION_ACTIVE", root.GetProperty("mode").GetString());
        Assert.Equal("PROCRASTINATION", root.GetProperty("last_active_mode").GetString());
        Assert.Equal("LOSS", root.GetProperty("outcome").GetString());

        var fresh = EngineState.CreateFresh("2026-11-26", Defaults());
        store.Save(fresh);
        using var doc2 = JsonDocument.Parse(File.ReadAllBytes(store.FilePath));
        Assert.Equal(JsonValueKind.Null, doc2.RootElement.GetProperty("outcome").ValueKind);
        Assert.Equal("PAUSED", doc2.RootElement.GetProperty("mode").GetString());
    }

    [Fact]
    public void Save_keeps_previous_file_as_bak()
    {
        var store = new JsonStateStore(_dir);
        store.Save(Sample(1));
        store.Save(Sample(2));
        Assert.True(File.Exists(store.BackupPath));
        Assert.False(File.Exists(store.TempPath));
        Assert.Equal(2, store.Load().State!.FocusRemainingMs);
    }

    [Fact]
    public void Truncated_state_json_recovers_from_bak()
    {
        var store = new JsonStateStore(_dir);
        store.Save(Sample(1));
        store.Save(Sample(2));
        byte[] bytes = File.ReadAllBytes(store.FilePath);
        File.WriteAllBytes(store.FilePath, bytes[..(bytes.Length / 2)]);

        var r = store.Load();
        Assert.Equal(StateLoadSource.Backup, r.Source);
        Assert.NotNull(r.PrimaryError);
        Assert.Equal(1, r.State!.FocusRemainingMs);
    }

    [Fact]
    public void Leftover_tmp_with_missing_state_json_recovers_from_bak_and_tmp_is_ignored()
    {
        var store = new JsonStateStore(_dir);
        store.Save(Sample(1));
        store.Save(Sample(2));
        // Simulate a crash mid-save: partial .tmp on disk, state.json gone.
        File.WriteAllText(store.TempPath, "{\"schema_version\":1,\"day_key\":\"2026-11-26\",\"focus_rem");
        File.Delete(store.FilePath);

        var r = store.Load();
        Assert.Equal(StateLoadSource.Backup, r.Source);
        Assert.Equal(1, r.State!.FocusRemainingMs);
        Assert.False(File.Exists(store.TempPath));

        store.Save(Sample(3)); // a later save still works
        Assert.Equal(3, store.Load().State!.FocusRemainingMs);
    }

    [Fact]
    public void Leftover_tmp_beside_good_state_json_is_ignored()
    {
        var store = new JsonStateStore(_dir);
        store.Save(Sample(5));
        File.WriteAllText(store.TempPath, "garbage");
        var r = store.Load();
        Assert.Equal(StateLoadSource.Primary, r.Source);
        Assert.Equal(5, r.State!.FocusRemainingMs);
    }

    [Fact]
    public void Both_files_bad_reports_failure()
    {
        var store = new JsonStateStore(_dir);
        File.WriteAllText(store.FilePath, "{ nope");
        File.WriteAllText(store.BackupPath, "");
        var r = store.Load();
        Assert.Null(r.State);
        Assert.Equal(StateLoadSource.None, r.Source);
        Assert.True(r.BothFailed);
    }

    [Fact]
    public void First_run_is_not_reported_as_a_failure()
    {
        var r = new JsonStateStore(_dir).Load();
        Assert.Equal(StateLoadSource.None, r.Source);
        Assert.False(r.BothFailed);
    }

    [Theory]
    [InlineData("{\"schema_version\":1,\"day_key\":\"not-a-day\"}")]
    [InlineData("{\"schema_version\":99,\"day_key\":\"2026-11-26\"}")]
    [InlineData("{\"schema_version\":1,\"day_key\":\"2026-11-26\",\"focus_remaining_ms\":-5}")]
    [InlineData("{\"schema_version\":1,\"day_key\":\"2026-11-26\",\"mode\":\"SPRINTING\"}")]
    public void Structurally_invalid_state_is_rejected(string json)
    {
        var store = new JsonStateStore(_dir);
        File.WriteAllText(store.FilePath, json);
        Assert.Null(store.Load().State);
    }

    [Theory]
    [InlineData(EngineMode.FocusActive)]
    [InlineData(EngineMode.ProcrastinationActive)]
    public void Saved_running_mode_always_boots_paused(EngineMode savedMode)
    {
        var store = new JsonStateStore(_dir);
        var st = Sample();
        st.Mode = savedMode;
        store.Save(st);

        var clock = new FakeClock(Noon);
        var e = new TimerEngine(clock, Defaults(), store.Load().State);
        Assert.Equal(EngineMode.Paused, e.Mode);
    }

    [Fact]
    public void Crash_loses_at_most_5_seconds()
    {
        var s = Defaults();
        var store = new JsonStateStore(_dir);
        var rng = new Random(7);

        for (int trial = 0; trial < 40; trial++)
        {
            var clock = new FakeClock(Noon);
            var e = new TimerEngine(clock, s, EngineState.CreateFresh(DayRules.DayKey(Noon, s.RolloverHour), s));
            e.SaveRequested += () => store.Save(e.Snapshot());

            e.Toggle();
            // Run a random amount of time with realistic ±jitter around the 250 ms tick, switching sometimes.
            int ticks = rng.Next(20, 400);
            for (int i = 0; i < ticks; i++)
            {
                clock.Advance(TimerEngine.TickIntervalMs + rng.Next(-20, 21));
                e.Tick();
                if (rng.Next(150) == 0) e.Toggle();
            }
            // Crash: the engine vanishes without a final save. Only the last autosave survives.
            var restored = store.Load().State!;
            long trueUsed = (s.FocusTargetMs - e.FocusRemainingMs) + (s.ProcrastinationAllowanceMs - e.ProcrastinationRemainingMs);
            long savedUsed = (s.FocusTargetMs - restored.FocusRemainingMs) + (s.ProcrastinationAllowanceMs - restored.ProcrastinationRemainingMs);
            Assert.InRange(trueUsed - savedUsed, 0, 5_000);
        }
    }

    [Fact]
    public void Settings_round_trip_and_bad_settings_fall_back_to_defaults()
    {
        var store = new AppSettingsStore(_dir);
        var s = new AppSettings { Volume = 0.25, Muted = true, HotkeyToggle = "Ctrl+Shift+F", OnProcrastinationExpired = ProcrastinationExpiredAction.AllowDebt };
        store.Save(s);
        var loaded = store.Load(out var err);
        Assert.Null(err);
        Assert.Equal(0.25, loaded.Volume);
        Assert.True(loaded.Muted);
        Assert.Equal("Ctrl+Shift+F", loaded.HotkeyToggle);
        Assert.Equal(ProcrastinationExpiredAction.AllowDebt, loaded.OnProcrastinationExpired);
        Assert.Contains("\"allow_debt\"", File.ReadAllText(store.FilePath));

        File.WriteAllText(store.FilePath, "{\"volume\": 7, \"rollover_hour\": 99}");
        var clamped = store.Load(out err);
        Assert.Null(err);
        Assert.Equal(1.0, clamped.Volume);
        Assert.Equal(23, clamped.RolloverHour);

        File.WriteAllText(store.FilePath, "{{{");
        var fallback = store.Load(out err);
        Assert.NotNull(err);
        Assert.Equal(new AppSettings().FocusTargetMs, fallback.FocusTargetMs);
    }
}
