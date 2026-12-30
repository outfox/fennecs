// SPDX-License-Identifier: MIT

namespace fennecs.demos.tinyffr.Engine;

/// <summary>
///     One demo "scene". It builds its TinyFFR resources in its constructor, hands its Scene and
///     Camera to <see cref="DemoHost.Present" />, and releases everything again in Dispose.
/// </summary>
public interface IDemo : IDisposable
{
    /// <summary>Headline shown at the top of the screen.</summary>
    string Title { get; }

    /// <summary>Explanatory text for the left-hand side of the screen. May change at runtime.</summary>
    string Info { get; }

    /// <summary>Short live statistics (entity counts and the like), refreshed a few times per second.</summary>
    string Stats { get; }

    /// <summary>Advance the simulation by one frame and hand the results to the renderer.</summary>
    void Update(float dt);
}
