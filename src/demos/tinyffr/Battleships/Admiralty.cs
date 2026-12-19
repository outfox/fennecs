// SPDX-License-Identifier: MIT

using System.Numerics;

namespace fennecs.demos.tinyffr.Battleships;

/// <summary>
/// AI for the game, controls the ships and their objectives.
/// </summary>
internal sealed class Admiralty(string name, int index, Vector2 position, Vector3 color)
{
    public readonly string Name = name;

    // Picks this faction's frames from the baked sprite strips.
    public readonly int Index = index;

    public readonly Vector2 Position = position;

    public readonly Vector3 Color = color;

    public int MaxFleetValue = 300;

    public float SpawnRadius = 500f;

    public float MinSpawnTime = 0.1f;

    public float MaxSpawnTime = 1f;

    private int _fleetValue;

    private float _spawnTimer;

    public int Score;

    public readonly List<Objective> Objectives = [];
    public Objective? FleetObjective;


    public void Process(BattleShipsDemo demo, float delta)
    {
        PickFleetObjective();

        RequisitionShips(demo, delta);
    }

    private void RequisitionShips(BattleShipsDemo demo, float delta)
    {
        if (_fleetValue >= MaxFleetValue) return;

        _spawnTimer -= delta;
        if (_spawnTimer > 0) return;

        _spawnTimer = Random.Shared.NextSingle() * MaxSpawnTime + MinSpawnTime;

        var spawnPosition = Position + new Vector2(
            (Random.Shared.NextSingle() * 2f - 1f) * SpawnRadius,
            (Random.Shared.NextSingle() * 2f - 1f) * SpawnRadius);

        var ship = new Ship(demo, this, spawnPosition);
        _fleetValue += ship.Points;
    }

    /// <summary>
    /// Losses free up fleet value, so the admiralty keeps requisitioning
    /// reinforcements and the battle never burns out.
    /// </summary>
    public void NotifyShipLost(Ship ship)
    {
        _fleetValue = Math.Max(0, _fleetValue - ship.Points);
    }

    private void ShuffleObjectives()
    {
        // Fisher-Yates shuffle
        for (var i = Objectives.Count - 1; i > 0; i--)
        {
            var j = Random.Shared.Next(i + 1);
            (Objectives[i], Objectives[j]) = (Objectives[j], Objectives[i]);
        }
    }


    private void PickFleetObjective()
    {
        // Already have an objective. No retreat! No prisoners!
        if (FleetObjective != null && FleetObjective.Controller != this) return;

        ShuffleObjectives();

        foreach (var objective in Objectives)
        {
            if (objective == FleetObjective) continue;
            if (objective.Controller == this) continue;

            FleetObjective = objective;
            return;
        }
    }
}


internal sealed class Objective(string name, Vector2 position)
{
    public const float CaptureTime = 10f;

    public readonly string Name = name;

    public readonly Vector2 Position = position;

    public float Radius = 500f;

    public float Timer;

    public Admiralty? Controller;
}
