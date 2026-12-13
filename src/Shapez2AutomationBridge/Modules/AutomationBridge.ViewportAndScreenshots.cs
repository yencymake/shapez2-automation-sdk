using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Exporter;
using Game.Core.Blueprint.Importer;
using Game.Core.Content.Islands;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using Game.Core.Simulation;
using Game.Content.Features.SpacePaths.IslandIO;
using Game.Content.Features.Fluids;
using Game.Interaction;
using Game.Interaction.EntitiesPlacement;
using Unity.Mathematics;
using UnityEngine;
using ILogger = Core.Logging.ILogger;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private string ScreenHitProbe(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        CameraController camera = session.PlayerInteractionOrchestrator?.CameraController;
        Viewport viewport = camera?.Viewport;
        if (camera == null || viewport == null)
        {
            return BuildResponseJson(id, op, ok: false, message: "camera viewport not available", dataJson: "{}");
        }

        var screenPosition = new float2(
            GetFloat(command, "x", Screen.width * 0.5f),
            GetFloat(command, "y", Screen.height * 0.5f));
        bool mustBeSelectable = GetBool(command, "mustBeSelectable", fallback: true);
        uint[] selectionBefore = session.LocalPlayer.InteractionState.IslandSelection
            .Select(value => value.Id.Id)
            .OrderBy(value => value)
            .ToArray();
        bool hit = SelectionUtils.TryFindIslandAtScreenPosition(
            viewport,
            in screenPosition,
            session.MapModel,
            mustBeSelectable,
            out IslandModel island,
            out GlobalChunkCoordinate chunk,
            out Ray ray,
            out float rayHitDistance,
            minLayerOverride: null,
            maxLayerOverride: null);
        uint[] selectionAfter = session.LocalPlayer.InteractionState.IslandSelection
            .Select(value => value.Id.Id)
            .OrderBy(value => value)
            .ToArray();

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "screenX", screenPosition.x, trailingComma: true);
        AppendJsonProperty(builder, "screenY", screenPosition.y, trailingComma: true);
        AppendJsonProperty(builder, "screenWidth", Screen.width, trailingComma: true);
        AppendJsonProperty(builder, "screenHeight", Screen.height, trailingComma: true);
        AppendJsonProperty(builder, "mustBeSelectable", mustBeSelectable, trailingComma: true);
        AppendJsonProperty(builder, "hit", hit, trailingComma: true);
        AppendJsonProperty(builder, "viewportZoom", viewport.Zoom, trailingComma: true);
        AppendJsonProperty(builder, "viewportTargetZoom", viewport.TargetZoom, trailingComma: true);
        AppendJsonProperty(builder, "viewportLayer", viewport.IslandLayer, trailingComma: true);
        AppendJsonProperty(builder, "chunkX", chunk.x, trailingComma: true);
        AppendJsonProperty(builder, "chunkY", chunk.y, trailingComma: true);
        AppendJsonProperty(builder, "chunkZ", chunk.z, trailingComma: true);
        AppendJsonProperty(builder, "rayOriginX", ray.origin.x, trailingComma: true);
        AppendJsonProperty(builder, "rayOriginY", ray.origin.y, trailingComma: true);
        AppendJsonProperty(builder, "rayOriginZ", ray.origin.z, trailingComma: true);
        AppendJsonProperty(builder, "rayDirectionX", ray.direction.x, trailingComma: true);
        AppendJsonProperty(builder, "rayDirectionY", ray.direction.y, trailingComma: true);
        AppendJsonProperty(builder, "rayDirectionZ", ray.direction.z, trailingComma: true);
        AppendJsonProperty(builder, "rayHitDistance", rayHitDistance, trailingComma: true);
        AppendJsonProperty(builder, "selectionUnchanged", selectionBefore.SequenceEqual(selectionAfter), trailingComma: true);
        builder.Append("\"island\":");
        builder.Append(hit && island != null ? FormatIslandJson(island) : "null");
        builder.Append('}');
        return BuildResponseJson(id, op, ok: true, message: hit ? "island hit" : "no island hit", dataJson: builder.ToString());
    }

    private string ViewportSnapshot(GameSessionOrchestrator session, string id, string op)
    {
        RequireSession(session);
        CameraController camera = session.PlayerInteractionOrchestrator?.CameraController;
        Viewport viewport = camera?.Viewport;
        if (camera == null || viewport == null)
        {
            return BuildResponseJson(id, op, ok: false, message: "camera viewport not available", dataJson: "{}");
        }

        const float valueTolerance = 0.01f;
        bool captureWithinTolerance =
            ViewportPositionPrecision.Matches(camera.CurrentPosition.x, viewport.Position.x) &&
            ViewportPositionPrecision.Matches(camera.CurrentPosition.y, viewport.Position.y) &&
            math.abs(viewport.Zoom - viewport.TargetZoom) <= valueTolerance &&
            AnglesWithinTolerance(viewport.Angle, camera.TargetAngle, valueTolerance) &&
            AnglesWithinTolerance(viewport.RotationDegrees, camera.TargetRotationDegrees, valueTolerance);

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "centerX", (float)viewport.Position.x, trailingComma: true);
        AppendJsonProperty(builder, "centerY", (float)viewport.Position.y, trailingComma: true);
        AppendJsonProperty(builder, "cameraX", (float)camera.CurrentPosition.x, trailingComma: true);
        AppendJsonProperty(builder, "cameraY", (float)camera.CurrentPosition.y, trailingComma: true);
        AppendJsonProperty(builder, "zoom", viewport.Zoom, trailingComma: true);
        AppendJsonProperty(builder, "targetZoom", viewport.TargetZoom, trailingComma: true);
        AppendJsonProperty(builder, "z", viewport.IslandLayer, trailingComma: true);
        AppendJsonProperty(builder, "angle", viewport.Angle, trailingComma: true);
        AppendJsonProperty(builder, "cameraTargetAngle", camera.TargetAngle, trailingComma: true);
        AppendJsonProperty(builder, "rotationDegrees", viewport.RotationDegrees, trailingComma: true);
        AppendJsonProperty(builder, "cameraTargetRotationDegrees", camera.TargetRotationDegrees, trailingComma: true);
        AppendJsonProperty(builder, "captureWithinTolerance", captureWithinTolerance, trailingComma: false);
        builder.Append('}');

        return BuildResponseJson(id, op, ok: true, message: "viewport snapshot", dataJson: builder.ToString());
    }

    private static bool AnglesWithinTolerance(float current, float target, float tolerance)
    {
        float difference = math.abs(current - target) % 360f;
        return math.min(difference, 360f - difference) <= tolerance;
    }

    private string FocusIsland(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        IslandId islandId = new IslandId(GetUInt(command, "islandId", GetUInt(command, "id", 0)));
        if (!session.MapModel.TryGetIsland(islandId, out IslandModel island))
        {
            return BuildResponseJson(id, op, ok: false, message: $"island not found: {islandId}", dataJson: "{}");
        }

        CameraController camera = session.PlayerInteractionOrchestrator?.CameraController;
        Viewport viewport = camera?.Viewport;
        if (camera == null || viewport == null)
        {
            return BuildResponseJson(id, op, ok: false, message: "camera viewport not available", dataJson: "{}");
        }

        if (!TryResolveIslandViewPreset(
                command,
                out string viewPreset,
                out float presetZoom,
                out float presetAngle,
                out float presetRotationDegrees,
                out string presetError))
        {
            return BuildResponseJson(id, op, ok: false, message: presetError, dataJson: "{}");
        }

        double2 center = ComputeIslandViewportCenter(island);
        bool hasPreset = !string.IsNullOrWhiteSpace(viewPreset);
        bool hasExplicitZoom = command.ContainsKey("nativeZoom") || command.ContainsKey("zoom");
        float zoom = hasPreset && !hasExplicitZoom
            ? presetZoom
            : ResolveFocusZoom(island, command);
        float angle = GetFloat(command, "angle", hasPreset ? presetAngle : viewport.Angle);
        float rotationDegrees = GetFloat(
            command,
            "rotationDegrees",
            hasPreset ? presetRotationDegrees : viewport.RotationDegrees);

        ApplyViewportWithStabilization(
            camera,
            viewport,
            center,
            zoom,
            angle,
            rotationDegrees,
            island.Transform.Position.z,
            id,
            op,
            BuildFocusIslandJson(island, center, zoom, angle, rotationDegrees, viewPreset));

        return null;
     }

    private string FocusPosition(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        CameraController camera = session.PlayerInteractionOrchestrator?.CameraController;
        Viewport viewport = camera?.Viewport;
        if (camera == null || viewport == null)
        {
            return BuildResponseJson(id, op, ok: false, message: "camera viewport not available", dataJson: "{}");
        }

        var center = new double2(
            GetFloat(command, "x", (float)viewport.Position.x),
            GetFloat(command, "y", (float)viewport.Position.y));
        float zoom = GetFloat(command, "zoom", viewport.Zoom);
        float angle = GetFloat(command, "angle", viewport.Angle);
        float rotationDegrees = GetFloat(command, "rotationDegrees", viewport.RotationDegrees);
        short layer = (short)GetInt(command, "z", viewport.IslandLayer);

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "centerX", (float)center.x, trailingComma: true);
        AppendJsonProperty(builder, "centerY", (float)center.y, trailingComma: true);
        AppendJsonProperty(builder, "zoom", zoom, trailingComma: true);
        AppendJsonProperty(builder, "z", layer, trailingComma: true);
        AppendJsonProperty(builder, "angle", angle, trailingComma: true);
        AppendJsonProperty(builder, "rotationDegrees", rotationDegrees, trailingComma: false);
        builder.Append('}');

        ApplyViewportWithStabilization(
            camera,
            viewport,
            center,
            zoom,
            angle,
            rotationDegrees,
            layer,
            id,
            op,
            builder.ToString());

        return null;
    }

    private string FocusChunk(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        CameraController camera = session.PlayerInteractionOrchestrator?.CameraController;
        Viewport viewport = camera?.Viewport;
        if (camera == null || viewport == null)
        {
            return BuildResponseJson(id, op, ok: false, message: "camera viewport not available", dataJson: "{}");
        }

        var chunk = new GlobalChunkCoordinate(
            GetInt(command, "x", 0),
            GetInt(command, "y", 0),
            checked((short)GetInt(command, "z", 0)));
        float3 center_W = chunk.ToCenter_W();
        var center = new double2(center_W.x, center_W.z);
        float zoom = GetFloat(command, "zoom", viewport.Zoom);
        float angle = GetFloat(command, "angle", viewport.Angle);
        float rotationDegrees = GetFloat(command, "rotationDegrees", viewport.RotationDegrees);

        ApplyViewportWithStabilization(
            camera,
            viewport,
            center,
            zoom,
            angle,
            rotationDegrees,
            chunk.z,
            id,
            op,
            "{}",
            new CoordinatePlacementDiagnostics(chunk));

        return null;
    }

    private static void ApplyViewportImmediately(
        CameraController camera,
        Viewport viewport,
        double2 center,
        float zoom,
        float angle,
        float rotationDegrees,
        short layer)
    {
        viewport.Position = center;
        viewport.Zoom = zoom;
        viewport.TargetZoom = zoom;
        viewport.Angle = angle;
        viewport.RotationDegrees = rotationDegrees;
        viewport.SetIslandLayer(layer, false);
        viewport.SetBuildingLayer(layer, false);
        camera.TargetPosition = null;
        camera.CurrentPosition = center;
        camera.TargetAngle = angle;
        camera.TargetRotationDegrees = rotationDegrees;
        camera.PositionDirty = true;
        camera.ZoomDirty = true;
        camera.AngleDirty = true;
        camera.RotationDirty = true;
        camera.Update_ApplyDirtyChangesToCamera();
        camera.CacheViewportValues();
    }

    private void ApplyViewportWithStabilization(
        CameraController camera,
        Viewport viewport,
        double2 center,
        float zoom,
        float angle,
        float rotationDegrees,
        short layer,
        string responseId,
        string responseOp,
        string responseDataJson,
        CoordinatePlacementDiagnostics coordinateDiagnostics = null)
    {
        if (!ViewportPositionPrecision.Supported(center.x) || !ViewportPositionPrecision.Supported(center.y))
            throw new ArgumentException("viewport coordinate precision exceeds half a native tile");
        FailPendingViewportResponse("superseded by a newer viewport command");
        ApplyViewportImmediately(
            camera,
            viewport,
            center,
            zoom,
            angle,
            rotationDegrees,
            layer);
        pendingViewportApplication = new PendingViewportApplication(
            center,
            zoom,
            angle,
            rotationDegrees,
            layer,
            ViewportStabilizationFrameCount,
            responseId,
            responseOp,
            responseDataJson,
            coordinateDiagnostics);
    }

    private void ApplyPendingViewport(GameSessionOrchestrator session)
    {
        PendingViewportApplication pending = pendingViewportApplication;
        if (pending == null)
        {
            return;
        }

        CameraController camera = session?.PlayerInteractionOrchestrator?.CameraController;
        Viewport viewport = camera?.Viewport;
        if (camera == null || viewport == null)
        {
            FailPendingViewportResponse("camera viewport became unavailable during stabilization");
            return;
        }

        if (pending.RemainingFrames > 0)
        {
            ApplyViewportImmediately(
                camera,
                viewport,
                pending.Center,
                pending.Zoom,
                pending.Angle,
                pending.RotationDegrees,
                pending.Layer);
            pending.RemainingFrames--;
            return;
        }

        pending.VerificationFrames++;
        if (!ViewportMatchesTarget(camera, viewport, pending))
        {
            if (pending.VerificationFrames >= PendingViewportApplication.MaxVerificationFrames)
            {
                string failedData = BuildMeasuredViewportJson(session, pending.ResponseDataJson, camera, viewport, pending);
                WriteTextAtomic(
                    Path.Combine(outboxDirectory, pending.ResponseId + ".json"),
                    BuildResponseJson(
                        pending.ResponseId,
                        pending.ResponseOp,
                        ok: false,
                        message: "viewport did not stabilize at the requested target",
                        dataJson: failedData));
                pendingViewportApplication = null;
                return;
            }

            ApplyViewportImmediately(
                camera,
                viewport,
                pending.Center,
                pending.Zoom,
                pending.Angle,
                pending.RotationDegrees,
                pending.Layer);
            return;
        }

        string responseData = BuildMeasuredViewportJson(session, pending.ResponseDataJson, camera, viewport, pending);
        pendingViewportApplication = null;
        if (pending.Screenshot != null)
        {
            BeginScreenshotCapture(
                pending.ResponseId,
                pending.ResponseOp,
                pending.Screenshot.Path,
                pending.Screenshot.SuperSize,
                responseData);
            return;
        }

        WriteTextAtomic(
            Path.Combine(outboxDirectory, pending.ResponseId + ".json"),
            BuildResponseJson(
                pending.ResponseId,
                pending.ResponseOp,
                ok: true,
                message: "viewport stabilized",
                dataJson: responseData));
    }

    private string CaptureScreenshot(
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        string requestedPath = GetString(command, "path", string.Empty);
        string path = string.IsNullOrWhiteSpace(requestedPath)
            ? Path.Combine(rootDirectory, "screenshots", $"{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss-fff}.png")
            : requestedPath;

        path = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        int superSize = Math.Max(1, Math.Min(GetInt(command, "superSize", 1), 4));
        BeginScreenshotCapture(id, op, path, superSize, "{}");
        return null;
    }

    private string FocusIslandScreenshot(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        string focusResponse = FocusIsland(session, id, op, command);
        if (focusResponse != null)
        {
            return focusResponse;
        }

        QueueScreenshotAfterViewportStabilization(command);
        return null;
    }

    private void QueueScreenshotAfterViewportStabilization(
        IReadOnlyDictionary<string, string> command)
    {
        string requestedPath = GetString(command, "path", string.Empty);
        string path = string.IsNullOrWhiteSpace(requestedPath)
            ? Path.Combine(rootDirectory, "screenshots", $"{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss-fff}.png")
            : requestedPath;
        path = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        int superSize = Math.Max(1, Math.Min(GetInt(command, "superSize", 1), 4));
        if (pendingViewportApplication == null)
        {
            throw new InvalidOperationException("viewport stabilization was not queued");
        }

        pendingViewportApplication.Screenshot = new PendingScreenshotRequest(path, superSize);
    }

    private void ProcessPendingScreenshotCaptures()
    {
        for (int index = pendingScreenshotCaptures.Count - 1; index >= 0; index--)
        {
            PendingScreenshotCapture pending = pendingScreenshotCaptures[index];
            pending.WaitedFrames++;
            if (!TryGetCompletedScreenshotFile(pending, out long fileLength, out long lastWriteUnixMs))
            {
                if (pending.WaitedFrames >= PendingScreenshotCapture.MaxWaitFrames)
                {
                    WriteTextAtomic(
                        Path.Combine(outboxDirectory, pending.ResponseId + ".json"),
                        BuildResponseJson(
                            pending.ResponseId,
                            pending.ResponseOp,
                            ok: false,
                            message: "screenshot file was not written before the frame deadline",
                            dataJson: BuildScreenshotProofJson(
                                pending.ResponseDataJson,
                                pending,
                                fileExists: File.Exists(pending.Path),
                                fileLength,
                                lastWriteUnixMs)));
                    pendingScreenshotCaptures.RemoveAt(index);
                }
                continue;
            }

            WriteTextAtomic(
                Path.Combine(outboxDirectory, pending.ResponseId + ".json"),
                BuildResponseJson(
                    pending.ResponseId,
                    pending.ResponseOp,
                    ok: true,
                    message: "screenshot written",
                    dataJson: BuildScreenshotProofJson(
                        pending.ResponseDataJson,
                        pending,
                        fileExists: true,
                        fileLength,
                        lastWriteUnixMs)));
            pendingScreenshotCaptures.RemoveAt(index);
        }
    }

    private void BeginScreenshotCapture(
        string responseId,
        string responseOp,
        string path,
        int superSize,
        string responseDataJson)
    {
        var existing = new FileInfo(path);
        long previousLength = existing.Exists ? existing.Length : -1;
        long previousLastWriteUnixMs = existing.Exists
            ? new DateTimeOffset(existing.LastWriteTimeUtc).ToUnixTimeMilliseconds()
            : -1;
        long requestedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        ScreenCapture.CaptureScreenshot(path, superSize);
        pendingScreenshotCaptures.Add(new PendingScreenshotCapture(
            responseId,
            responseOp,
            path,
            superSize,
            responseDataJson,
            requestedUnixMs,
            previousLength,
            previousLastWriteUnixMs));
    }

    private static bool TryGetCompletedScreenshotFile(
        PendingScreenshotCapture pending,
        out long fileLength,
        out long lastWriteUnixMs)
    {
        var file = new FileInfo(pending.Path);
        if (!file.Exists)
        {
            fileLength = 0;
            lastWriteUnixMs = 0;
            return false;
        }

        fileLength = file.Length;
        lastWriteUnixMs = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds();
        bool changed = pending.PreviousLength < 0 ||
                       fileLength != pending.PreviousLength ||
                       lastWriteUnixMs > pending.PreviousLastWriteUnixMs;
        return pending.WaitedFrames > 0 && fileLength > 0 && changed;
    }

    private static bool ViewportMatchesTarget(
        CameraController camera,
        Viewport viewport,
        PendingViewportApplication pending)
    {
        const float valueTolerance = 0.01f;
        return ViewportPositionPrecision.Matches(viewport.Position.x, pending.Center.x) &&
               ViewportPositionPrecision.Matches(viewport.Position.y, pending.Center.y) &&
               ViewportPositionPrecision.Matches(camera.CurrentPosition.x, pending.Center.x) &&
               ViewportPositionPrecision.Matches(camera.CurrentPosition.y, pending.Center.y) &&
               math.abs(viewport.Zoom - pending.Zoom) <= valueTolerance &&
               math.abs(viewport.TargetZoom - pending.Zoom) <= valueTolerance &&
               math.abs(viewport.Angle - pending.Angle) <= valueTolerance &&
               math.abs(viewport.RotationDegrees - pending.RotationDegrees) <= valueTolerance &&
               viewport.IslandLayer == pending.Layer;
    }

    private static string BuildMeasuredViewportJson(
        GameSessionOrchestrator session,
        string responseDataJson,
        CameraController camera,
        Viewport viewport,
        PendingViewportApplication pending)
    {
        StringBuilder builder = BeginExtendedJsonObject(responseDataJson);
        AppendJsonProperty(builder, "actualCenterX", (float)viewport.Position.x, trailingComma: true);
        AppendJsonProperty(builder, "actualCenterY", (float)viewport.Position.y, trailingComma: true);
        AppendJsonProperty(builder, "actualCameraX", (float)camera.CurrentPosition.x, trailingComma: true);
        AppendJsonProperty(builder, "actualCameraY", (float)camera.CurrentPosition.y, trailingComma: true);
        AppendJsonProperty(builder, "actualZoom", viewport.Zoom, trailingComma: true);
        AppendJsonProperty(builder, "actualTargetZoom", viewport.TargetZoom, trailingComma: true);
        AppendJsonProperty(builder, "actualLayer", viewport.IslandLayer, trailingComma: true);
        AppendJsonProperty(builder, "actualAngle", viewport.Angle, trailingComma: true);
        AppendJsonProperty(builder, "actualRotationDegrees", viewport.RotationDegrees, trailingComma: true);
        AppendJsonProperty(builder, "stabilizationFrames", ViewportStabilizationFrameCount, trailingComma: true);
        AppendJsonProperty(builder, "verificationFrames", pending.VerificationFrames, trailingComma: true);
        AppendJsonProperty(builder, "positionToleranceWorldX", (float)ViewportPositionPrecision.Tolerance(pending.Center.x), trailingComma: true);
        AppendJsonProperty(builder, "positionToleranceWorldY", (float)ViewportPositionPrecision.Tolerance(pending.Center.y), trailingComma: true);
        AppendJsonProperty(builder, "withinTolerance", ViewportMatchesTarget(camera, viewport, pending), trailingComma: pending.CoordinateDiagnostics != null);
        if (pending.CoordinateDiagnostics != null)
        {
            AppendCoordinatePlacementDiagnosticsJson(
                builder,
                session,
                pending.CoordinateDiagnostics.RequestedChunk,
                trailingComma: false);
        }
        builder.Append('}');
        return builder.ToString();
    }

    private static string BuildCoordinatePlacementDiagnosticsJson(
        GameSessionOrchestrator session,
        GlobalChunkCoordinate requestedChunk,
        IslandModel? existingIsland = null)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendCoordinatePlacementDiagnosticsJson(builder, session, requestedChunk, trailingComma: existingIsland != null);
        if (existingIsland != null)
        {
            builder.Append("\"existingIsland\":");
            builder.Append(FormatIslandJson(existingIsland.Value));
        }
        builder.Append('}');
        return builder.ToString();
    }

    private static void AppendCoordinatePlacementDiagnosticsJson(
        StringBuilder builder,
        GameSessionOrchestrator session,
        GlobalChunkCoordinate requestedChunk,
        bool trailingComma)
    {
        CameraController cameraController = session?.PlayerInteractionOrchestrator?.CameraController;
        Viewport viewport = cameraController?.Viewport;
        Camera camera = viewport?.MainCamera;
        float3 resolvedWorld = requestedChunk.ToCenter_W();
        Vector3 projected = camera == null
            ? new Vector3(float.NaN, float.NaN, float.NaN)
            : camera.WorldToScreenPoint((Vector3)resolvedWorld);
        int screenX = float.IsNaN(projected.x) ? 0 : Mathf.RoundToInt(projected.x);
        int screenY = float.IsNaN(projected.y) ? 0 : Mathf.RoundToInt(Screen.height - projected.y);
        bool inViewport = camera != null && projected.z > 0.0f &&
            screenX >= 0 && screenX < Screen.width && screenY >= 0 && screenY < Screen.height;

        builder.Append("\"coordinateDiagnostics\":{");
        AppendJsonProperty(builder, "requestedChunkX", requestedChunk.x, trailingComma: true);
        AppendJsonProperty(builder, "requestedChunkY", requestedChunk.y, trailingComma: true);
        AppendJsonProperty(builder, "requestedChunkZ", requestedChunk.z, trailingComma: true);
        AppendJsonProperty(builder, "resolvedWorldX", resolvedWorld.x, trailingComma: true);
        AppendJsonProperty(builder, "resolvedWorldY", resolvedWorld.y, trailingComma: true);
        AppendJsonProperty(builder, "resolvedWorldZ", resolvedWorld.z, trailingComma: true);
        AppendJsonProperty(builder, "actualViewportCenterX", viewport == null ? float.NaN : (float)viewport.Position.x, trailingComma: true);
        AppendJsonProperty(builder, "actualViewportCenterY", viewport == null ? float.NaN : (float)viewport.Position.y, trailingComma: true);
        AppendJsonProperty(builder, "actualCameraCenterX", cameraController == null ? float.NaN : (float)cameraController.CurrentPosition.x, trailingComma: true);
        AppendJsonProperty(builder, "actualCameraCenterY", cameraController == null ? float.NaN : (float)cameraController.CurrentPosition.y, trailingComma: true);
        AppendJsonProperty(builder, "projectedScreenX", screenX, trailingComma: true);
        AppendJsonProperty(builder, "projectedScreenY", screenY, trailingComma: true);
        AppendJsonProperty(builder, "projectedDepth", projected.z, trailingComma: true);
        AppendJsonProperty(builder, "screenWidth", Screen.width, trailingComma: true);
        AppendJsonProperty(builder, "screenHeight", Screen.height, trailingComma: true);
        AppendJsonProperty(builder, "inViewport", inViewport, trailingComma: true);
        AppendJsonProperty(builder, "placementKind", InspectPlacementState(session).Kind, trailingComma: true);
        AppendJsonProperty(builder, "frameNumber", Time.frameCount, trailingComma: false);
        builder.Append('}');
        if (trailingComma)
        {
            builder.Append(',');
        }
    }

    private static string BuildScreenshotProofJson(
        string responseDataJson,
        PendingScreenshotCapture pending,
        bool fileExists,
        long fileLength,
        long lastWriteUnixMs)
    {
        StringBuilder builder = BeginExtendedJsonObject(responseDataJson);
        AppendJsonProperty(builder, "path", pending.Path, trailingComma: true);
        AppendJsonProperty(builder, "superSize", pending.SuperSize, trailingComma: true);
        AppendJsonProperty(builder, "fileExists", fileExists, trailingComma: true);
        AppendJsonProperty(builder, "fileLength", fileLength, trailingComma: true);
        AppendJsonProperty(builder, "lastWriteUnixMs", lastWriteUnixMs, trailingComma: true);
        AppendJsonProperty(builder, "captureRequestedUnixMs", pending.RequestedUnixMs, trailingComma: true);
        AppendJsonProperty(builder, "captureWaitFrames", pending.WaitedFrames, trailingComma: false);
        builder.Append('}');
        return builder.ToString();
    }

    private static StringBuilder BeginExtendedJsonObject(string dataJson)
    {
        string value = string.IsNullOrWhiteSpace(dataJson) ? "{}" : dataJson.Trim();
        if (value.Length < 2 || value[0] != '{' || value[value.Length - 1] != '}')
        {
            throw new InvalidOperationException("deferred response data must be a JSON object");
        }

        var builder = new StringBuilder(value.Substring(0, value.Length - 1));
        if (builder.Length > 1)
        {
            builder.Append(',');
        }
        return builder;
    }

    private void FailPendingViewportResponse(string message)
    {
        PendingViewportApplication pending = pendingViewportApplication;
        if (pending == null)
        {
            return;
        }

        WriteTextAtomic(
            Path.Combine(outboxDirectory, pending.ResponseId + ".json"),
            BuildResponseJson(
                pending.ResponseId,
                pending.ResponseOp,
                ok: false,
                message,
                dataJson: pending.ResponseDataJson));
        pendingViewportApplication = null;
    }

    private static double2 ComputeIslandViewportCenter(IslandModel island)
    {
        List<GlobalChunkCoordinate> chunks = island.Chunks.ToList();
        if (chunks == null || chunks.Count == 0)
        {
            float3 fallback = island.Transform.Position.ToCenter_W(0.0f);
            return new double2(fallback.x, fallback.z);
        }

        double x = 0.0;
        double z = 0.0;
        foreach (GlobalChunkCoordinate chunk in chunks)
        {
            float3 center = chunk.ToCenter_W(0.0f);
            x += center.x;
            z += center.z;
        }

        return new double2(x / chunks.Count, z / chunks.Count);
    }

    private static float ResolveFocusZoom(IslandModel island, IReadOnlyDictionary<string, string> command)
    {
        const float defaultSingleChunkZoom = 180.0f;
        if (command.TryGetValue("nativeZoom", out string nativeZoomValue) &&
            float.TryParse(nativeZoomValue, NumberStyles.Float, CultureInfo.InvariantCulture, out float nativeZoom))
        {
            return Math.Max(20.0f, Math.Min(500.0f, nativeZoom));
        }

        float requestedZoom = GetFloat(command, "zoom", 0.0f);
        if (requestedZoom > 0.0f)
        {
            return requestedZoom < 10.0f
                ? Math.Max(40.0f, Math.Min(360.0f, defaultSingleChunkZoom * requestedZoom))
                : Math.Max(20.0f, Math.Min(500.0f, requestedZoom));
        }

        IReadOnlyList<GlobalChunkCoordinate> chunks = island == null
            ? Array.Empty<GlobalChunkCoordinate>()
            : island.Chunks.ToList();
        if (chunks.Count == 0)
        {
            return defaultSingleChunkZoom;
        }

        int minX = chunks.Min(chunk => chunk.x);
        int maxX = chunks.Max(chunk => chunk.x);
        int minY = chunks.Min(chunk => chunk.y);
        int maxY = chunks.Max(chunk => chunk.y);
        int footprintSpan = Math.Max(1, Math.Max(maxX - minX + 1, maxY - minY + 1));
        float fitZoom = defaultSingleChunkZoom * Math.Max(1.0f, footprintSpan * 0.85f);
        return Math.Max(defaultSingleChunkZoom, Math.Min(500.0f, fitZoom));
    }

    private static bool TryResolveIslandViewPreset(
        IReadOnlyDictionary<string, string> command,
        out string viewPreset,
        out float zoom,
        out float angle,
        out float rotationDegrees,
        out string error)
    {
        viewPreset = GetString(command, "viewPreset", string.Empty).Trim().ToLowerInvariant();
        zoom = 0.0f;
        angle = 0.0f;
        rotationDegrees = 0.0f;
        error = string.Empty;

        switch (viewPreset)
        {
            case "":
                return true;
            case "single-platform":
                zoom = 34.0f;
                angle = 90.0f;
                rotationDegrees = 0.0f;
                return true;
            case "platform-interaction":
            case "interstellar":
                zoom = 180.0f;
                angle = 90.0f;
                rotationDegrees = 0.0f;
                return true;
            default:
                error = $"unknown island view preset: {viewPreset}; expected single-platform, platform-interaction, or interstellar";
                return false;
        }
    }

    private static string BuildFocusIslandJson(
        IslandModel island,
        double2 center,
        float zoom,
        float angle,
        float rotationDegrees,
        string viewPreset)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "islandId", island.Id.ToString(), trailingComma: true);
        AppendJsonProperty(builder, "definition", island.DefinitionId.ToString(), trailingComma: true);
        AppendJsonProperty(builder, "centerX", (float)center.x, trailingComma: true);
        AppendJsonProperty(builder, "centerY", (float)center.y, trailingComma: true);
        AppendJsonProperty(builder, "zoom", zoom, trailingComma: true);
        AppendJsonProperty(builder, "angle", angle, trailingComma: true);
        AppendJsonProperty(builder, "rotationDegrees", rotationDegrees, trailingComma: true);
        AppendJsonProperty(builder, "viewPreset", viewPreset, trailingComma: false);
        builder.Append('}');
        return builder.ToString();
    }


    private string CoordinateOverlay(
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        bool enabled = GetBool(command, "enabled", PlatformChunkCoordinateOverlay.Enabled);
        int maxLabelsFallback = enabled &&
            !command.ContainsKey("maxLabels") &&
            PlatformChunkCoordinateOverlay.MaxLabels == 0
                ? PlatformChunkCoordinateOverlay.DefaultLabelLimit
                : PlatformChunkCoordinateOverlay.MaxLabels;
        int maxLabels = Math.Max(
            0,
            Math.Min(2000, GetInt(command, "maxLabels", maxLabelsFallback)));
        PlatformChunkCoordinateOverlay.Configure(enabled, maxLabels);

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "enabled", PlatformChunkCoordinateOverlay.Enabled, trailingComma: true);
        AppendJsonProperty(builder, "maxLabels", PlatformChunkCoordinateOverlay.MaxLabels, trailingComma: true);
        AppendJsonProperty(builder, "labelCount", PlatformChunkCoordinateOverlay.VisibleLabelCount, trailingComma: true);
        AppendJsonProperty(builder, "visibleLabelCount", PlatformChunkCoordinateOverlay.VisibleLabelCount, trailingComma: true);
        AppendJsonProperty(builder, "toggleKey", PlatformChunkCoordinateOverlay.ToggleKeyName, trailingComma: false);
        builder.Append('}');

        return BuildResponseJson(id, op, ok: true, message: "ok", dataJson: builder.ToString());
    }


    private sealed class PendingViewportApplication
    {
        public const int MaxVerificationFrames = 60;

        public PendingViewportApplication(
            double2 center,
            float zoom,
            float angle,
            float rotationDegrees,
            short layer,
            int remainingFrames,
            string responseId,
            string responseOp,
            string responseDataJson,
            CoordinatePlacementDiagnostics coordinateDiagnostics)
        {
            Center = center;
            Zoom = zoom;
            Angle = angle;
            RotationDegrees = rotationDegrees;
            Layer = layer;
            RemainingFrames = remainingFrames;
            ResponseId = responseId;
            ResponseOp = responseOp;
            ResponseDataJson = responseDataJson;
            CoordinateDiagnostics = coordinateDiagnostics;
        }

        public double2 Center { get; }
        public float Zoom { get; }
        public float Angle { get; }
        public float RotationDegrees { get; }
        public short Layer { get; }
        public int RemainingFrames { get; set; }
        public int VerificationFrames { get; set; }
        public string ResponseId { get; }
        public string ResponseOp { get; }
        public string ResponseDataJson { get; }
        public CoordinatePlacementDiagnostics CoordinateDiagnostics { get; }
        public PendingScreenshotRequest Screenshot { get; set; }
    }

    private sealed class CoordinatePlacementDiagnostics
    {
        public CoordinatePlacementDiagnostics(GlobalChunkCoordinate requestedChunk)
        {
            RequestedChunk = requestedChunk;
        }

        public GlobalChunkCoordinate RequestedChunk { get; }
    }

    private sealed class PendingScreenshotRequest
    {
        public PendingScreenshotRequest(string path, int superSize)
        {
            Path = path;
            SuperSize = superSize;
        }

        public string Path { get; }
        public int SuperSize { get; }
    }

    private sealed class PendingScreenshotCapture
    {
        public const int MaxWaitFrames = 120;

        public PendingScreenshotCapture(
            string responseId,
            string responseOp,
            string path,
            int superSize,
            string responseDataJson,
            long requestedUnixMs,
            long previousLength,
            long previousLastWriteUnixMs)
        {
            ResponseId = responseId;
            ResponseOp = responseOp;
            Path = path;
            SuperSize = superSize;
            ResponseDataJson = responseDataJson;
            RequestedUnixMs = requestedUnixMs;
            PreviousLength = previousLength;
            PreviousLastWriteUnixMs = previousLastWriteUnixMs;
        }

        public string ResponseId { get; }
        public string ResponseOp { get; }
        public string Path { get; }
        public int SuperSize { get; }
        public string ResponseDataJson { get; }
        public long RequestedUnixMs { get; }
        public long PreviousLength { get; }
        public long PreviousLastWriteUnixMs { get; }
        public int WaitedFrames { get; set; }
    }


}
