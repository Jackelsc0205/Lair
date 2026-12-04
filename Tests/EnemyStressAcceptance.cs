using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Lair.Data;

namespace Lair.Tests;

public partial class EnemyStressAcceptance : Node
{
    private const int WarmupFrames = 60;
    private const int SampleFrames = 240;
    private const double MaximumAverageFrameMilliseconds = 33.34d;
    private const string GameScenePath = "res://Scenes/Game.tscn";
    private const string UnitScenePath = "res://Scenes/EnemyUnit.tscn";
    private const string PassMarker = "ENEMY_STRESS_PASS";
    private static readonly int[] SupportedCounts = [100, 250, 500];

    public override async void _Ready()
    {
        try
        {
            int unitCount = ParseUnitCount(OS.GetCmdlineUserArgs());
            await RunStressScenario(unitCount);
        }
        catch (Exception exception)
        {
            GetTree().Paused = false;
            Engine.TimeScale = 1d;
            GD.PushError($"ENEMY_STRESS_FAIL: {exception.Message}\n{exception.StackTrace}");
            GetTree().Quit(1);
        }
    }

    private async Task RunStressScenario(int unitCount)
    {
        PackedScene gameScene = GD.Load<PackedScene>(GameScenePath)
            ?? throw new InvalidOperationException($"Could not load {GameScenePath}.");
        PackedScene unitScene = GD.Load<PackedScene>(UnitScenePath)
            ?? throw new InvalidOperationException($"Could not load {UnitScenePath}.");
        GameRunController game = gameScene.Instantiate<GameRunController>();
        AddChild(game);
        await WaitFrames(4);

        EnemyDirector director = game.GetNode<EnemyDirector>("World/EnemyDirector");
        Battlefield battlefield = game.GetNode<Battlefield>("World/Battlefield");
        director.SetProcess(false);
        EnemyArchetypeDefinition archetype = director.Catalog?.Archetypes.Single(item => item.Id == "basicAngel")
            ?? throw new InvalidOperationException("Stress scenario could not resolve Basic Angel data.");
        Node2D container = new() { Name = "StressEnemies" };
        game.GetNode<Node2D>("World").AddChild(container);

        Vector2[] origins = BuildOrigins(unitCount, battlefield.Definition!, archetype.BodyRadius);
        Vector2[] destinations = BuildDestinations(unitCount, battlefield.Definition!, archetype.BodyRadius);
        List<EnemyUnit> units = new(unitCount);
        for (int index = 0; index < unitCount; index++)
        {
            EnemyUnit unit = unitScene.Instantiate<EnemyUnit>();
            unit.Name = $"stress_{index:D4}";
            unit.Initialize(
                archetype,
                "stress",
                "stress",
                "stress",
                index,
                origins[index],
                destinations[index]);
            container.AddChild(unit);
            units.Add(unit);
        }

        await WaitPhysicsFrames(WarmupFrames);
        Vector2[] sampleStarts = units.Select(unit => unit.Position).ToArray();
        Stopwatch stopwatch = Stopwatch.StartNew();
        await WaitPhysicsFrames(SampleFrames);
        stopwatch.Stop();

        double averageFrameMilliseconds = stopwatch.Elapsed.TotalMilliseconds / SampleFrames;
        int progressingUnits = 0;
        for (int index = 0; index < units.Count; index++)
        {
            Vector2 position = units[index].Position;
            Require(float.IsFinite(position.X) && float.IsFinite(position.Y), $"Unit {index} produced a non-finite position.");
            if (position.DistanceTo(sampleStarts[index]) > archetype.BodyRadius)
            {
                progressingUnits++;
            }
        }

        int requiredProgress = Mathf.CeilToInt(unitCount * 0.8f);
        Require(progressingUnits >= requiredProgress,
            $"Only {progressingUnits}/{unitCount} units made meaningful progress; required {requiredProgress}.");
        float maximumPenetration = MeasureMaximumPenetration(units, archetype.BodyRadius);
        Require(maximumPenetration <= archetype.BodyRadius * 0.5f,
            $"Maximum body penetration {maximumPenetration:F2} px exceeded half the configured radius.");
        Require(averageFrameMilliseconds <= MaximumAverageFrameMilliseconds,
            $"Average physics-frame time {averageFrameMilliseconds:F2} ms exceeded {MaximumAverageFrameMilliseconds:F2} ms.");

        GetTree().Paused = false;
        Engine.TimeScale = 1d;
        GD.Print(
            $"{PassMarker} count={unitCount} averageFrameMs={averageFrameMilliseconds.ToString("F2", CultureInfo.InvariantCulture)} " +
            $"maxPenetration={maximumPenetration.ToString("F2", CultureInfo.InvariantCulture)} progressing={progressingUnits}");
        GetTree().Quit(0);
    }

    private static Vector2[] BuildOrigins(int count, BattlefieldDefinition battlefield, float radius)
    {
        const int columns = 25;
        int rows = Mathf.CeilToInt(count / (float)columns);
        Vector2[] origins = new Vector2[count];
        VerticalEdgeDefinition west = battlefield.Field.WestEdge;
        VerticalEdgeDefinition east = battlefield.Field.EastEdge;
        float startX = Mathf.Lerp(west.X, east.X, 0.48f);
        float endX = east.X - (radius * 4f);

        for (int index = 0; index < count; index++)
        {
            int column = index % columns;
            int row = index / columns;
            float xFraction = columns == 1 ? 0f : column / (float)(columns - 1);
            float x = Mathf.Lerp(startX, endX, xFraction);
            float fieldFraction = (x - west.X) / (east.X - west.X);
            float top = Mathf.Lerp(west.TopY, east.TopY, fieldFraction);
            float bottom = Mathf.Lerp(west.BottomY, east.BottomY, fieldFraction);
            float yFraction = (row + 1f) / (rows + 1f);
            origins[index] = new Vector2(x, Mathf.Lerp(top + radius, bottom - radius, yFraction));
        }

        return origins;
    }

    private static Vector2[] BuildDestinations(int count, BattlefieldDefinition battlefield, float radius)
    {
        float spacing = (radius * 2f) + 2f;
        VerticalEdgeDefinition west = battlefield.Field.WestEdge;
        float firstY = west.TopY + radius + 1f;
        float lastY = west.BottomY - radius - 1f;
        int slotsPerRank = Mathf.FloorToInt((lastY - firstY) / spacing) + 1;
        Vector2[] destinations = new Vector2[count];

        for (int index = 0; index < count; index++)
        {
            int rank = index / slotsPerRank;
            int row = index % slotsPerRank;
            destinations[index] = new Vector2(
                west.X + radius + 1f + (rank * spacing),
                firstY + (row * spacing));
        }

        return destinations;
    }

    private static float MeasureMaximumPenetration(IReadOnlyList<EnemyUnit> units, float radius)
    {
        float minimumDistance = radius * 2f;
        float maximumPenetration = 0f;
        for (int first = 0; first < units.Count; first++)
        {
            for (int second = first + 1; second < units.Count; second++)
            {
                float distance = units[first].Position.DistanceTo(units[second].Position);
                maximumPenetration = Math.Max(maximumPenetration, minimumDistance - distance);
            }
        }

        return maximumPenetration;
    }

    private async Task WaitFrames(int count)
    {
        for (int index = 0; index < count; index++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private async Task WaitPhysicsFrames(int count)
    {
        for (int index = 0; index < count; index++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
    }

    private static int ParseUnitCount(string[] arguments)
    {
        string? countArgument = arguments.FirstOrDefault(argument => argument.StartsWith("--count=", StringComparison.Ordinal));
        if (countArgument is null || !int.TryParse(countArgument[8..], out int count) || !SupportedCounts.Contains(count))
        {
            throw new ArgumentException($"--count must be one of: {string.Join(", ", SupportedCounts)}.");
        }

        return count;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
