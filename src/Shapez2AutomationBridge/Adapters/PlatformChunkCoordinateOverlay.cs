using System;
using System.Collections.Generic;
using Game.Core.Coordinates;
using Unity.Mathematics;
using UnityEngine;

namespace Shapez2AutomationBridge;

internal static class PlatformChunkCoordinateOverlay
{
    private const float RefreshIntervalSeconds = 0.25f;
    private const float WorldHeightOffset = 0.24f;
    private const float LabelSize = 1.05f;
    private const int DefaultMaxLabels = 240;
    private const KeyCode ToggleKey = KeyCode.F8;

    private static readonly List<LabelEntry> Labels = new List<LabelEntry>();
    private static readonly quaternion LabelRotation = (quaternion)Quaternion.Euler(90.0f, 0.0f, 0.0f);
    private static readonly Color LabelColor = new Color(0.72f, 0.90f, 1.0f, 0.72f);

    private static GameSessionOrchestrator currentSession;
    private static float refreshAccumulator;

    public static bool Enabled { get; set; } = false;

    public static int MaxLabels { get; set; } = DefaultMaxLabels;

    public static int DefaultLabelLimit => DefaultMaxLabels;

    public static int VisibleLabelCount => Math.Min(Labels.Count, Math.Max(0, MaxLabels));

    public static string ToggleKeyName => ToggleKey.ToString();

    public static void Configure(bool enabled, int maxLabels)
    {
        Enabled = enabled;
        MaxLabels = maxLabels;
        if (!Enabled)
        {
            ClearCachedGeometry();
            return;
        }

        RefreshCachedGeometry();
        refreshAccumulator = 0.0f;
    }

    public static void Tick(GameSessionOrchestrator session, float deltaTime)
    {
        currentSession = session;
        HandleKeyboardToggle();

        if (!Enabled)
        {
            ClearCachedGeometry();
            return;
        }

        refreshAccumulator += Math.Max(0.0f, deltaTime);
        if (refreshAccumulator >= RefreshIntervalSeconds)
        {
            refreshAccumulator = 0.0f;
            RefreshCachedGeometry();
        }

        DrawOverlay();
    }

    public static void DisposeInstance()
    {
        currentSession = null;
        ClearCachedGeometry();
        refreshAccumulator = 0.0f;
    }

    private static void RefreshCachedGeometry()
    {
        ClearCachedGeometry();
        if (currentSession == null || !currentSession.IsInitialized || currentSession.MapModel == null)
        {
            return;
        }

        int labelLimit = Math.Max(0, MaxLabels);
        if (labelLimit == 0)
        {
            return;
        }

        foreach (IslandModel island in currentSession.MapModel.Islands)
        {
            foreach (GlobalChunkCoordinate chunk in island.Chunks)
            {
                if (Labels.Count < labelLimit)
                {
                    Labels.Add(new LabelEntry(
                        chunk.ToCenter_W(WorldHeightOffset),
                        $"{chunk.x},{chunk.y}" + (chunk.z == 0 ? string.Empty : $",L{chunk.z}")));
                }

                if (Labels.Count >= labelLimit)
                {
                    return;
                }
            }
        }
    }

    private static void DrawOverlay()
    {
        if (Labels.Count == 0)
        {
            return;
        }

        try
        {
            using (Drawing.CommandBuilder draw = Drawing.DrawingManager.GetBuilder(renderInGame: true))
            {
                int limit = Math.Min(Labels.Count, Math.Max(0, MaxLabels));
                for (int i = 0; i < limit; i++)
                {
                    LabelEntry label = Labels[i];
                    draw.Label3D(label.Position, LabelRotation, label.Text, LabelSize, Drawing.LabelAlignment.Center, LabelColor);
                }
            }
        }
        catch
        {
            // ALINE can be unavailable during session transitions; the next game tick will retry.
        }
    }

    private static void ClearCachedGeometry()
    {
        Labels.Clear();
    }

    private static void HandleKeyboardToggle()
    {
        try
        {
            if (Input.GetKeyDown(ToggleKey))
            {
                Enabled = !Enabled;
                ClearCachedGeometry();
                if (Enabled)
                {
                    RefreshCachedGeometry();
                }

                refreshAccumulator = 0.0f;
            }
        }
        catch
        {
            // Input can be unavailable during session transitions.
        }
    }

    private readonly struct LabelEntry
    {
        public LabelEntry(float3 position, string text)
        {
            Position = position;
            Text = text;
        }

        public float3 Position { get; }

        public string Text { get; }
    }
}
