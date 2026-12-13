using System;
using System.IO;
using System.Text;

namespace Shapez2AutomationRunner
{
    internal sealed class TargetPrepareCompletionTracker
    {
        private readonly string TargetSaveName;
        private readonly string TargetSaveId;
        public TargetPrepareCompletionTracker(string targetSaveName,string targetSaveId)
        {
            if(string.IsNullOrWhiteSpace(targetSaveName)) throw new ArgumentException("target-save-name-required");
            TargetSaveName=targetSaveName;
            TargetSaveId=Guid.Parse(targetSaveId).ToString("D");
        }
        private const string StageMarker = "Core:: Stage 4 - Init existing savegame";
        private const string PrepareMarker = "<Prepare>d__132:MoveNext took";
        private readonly StringBuilder pendingLine = new();

        public bool TargetInitializationStarted { get; private set; }
        public bool TargetPrepareCompleted { get; private set; }

        public bool IsQualifiedReady(bool sessionReady, bool targetSaveLoaded, bool writeCommandsAllowed,
            bool requireTargetPrepareCompletion) =>
            sessionReady && targetSaveLoaded && writeCommandsAllowed &&
            (!requireTargetPrepareCompletion || TargetPrepareCompleted);

        public void Feed(string delta)
        {
            foreach (char value in delta)
            {
                if (value == '\n')
                {
                    ProcessLine(pendingLine.ToString().TrimEnd('\r'));
                    pendingLine.Clear();
                }
                else
                {
                    pendingLine.Append(value);
                }
            }
        }

        public void ResetForLogRotation()
        {
            pendingLine.Clear();
            TargetInitializationStarted = false;
            TargetPrepareCompleted = false;
        }

        private void ProcessLine(string line)
        {
            if (line.Contains(StageMarker, StringComparison.OrdinalIgnoreCase))
            {
                bool isTarget = line.Contains(TargetSaveName, StringComparison.OrdinalIgnoreCase) ||
                                line.Contains(TargetSaveId, StringComparison.OrdinalIgnoreCase);
                TargetInitializationStarted = isTarget;
                TargetPrepareCompleted = false;
                if (isTarget && line.Contains(PrepareMarker, StringComparison.OrdinalIgnoreCase))
                    TargetPrepareCompleted = true;
                return;
            }

            if (TargetInitializationStarted &&
                line.Contains(PrepareMarker, StringComparison.OrdinalIgnoreCase))
            {
                TargetPrepareCompleted = true;
            }
        }

        public static void RunRegression()
        {
            const string fixtureId="11111111-2222-3333-4444-555555555555";
            var identity=TargetSaveIdentity.FromOpenResult("Automation Test",Path.Combine("C:\\saves",fixtureId,"backup.spz2"));
            var tracker = new TargetPrepareCompletionTracker(identity.Name,identity.Id);
            if (tracker.IsQualifiedReady(true, true, true, requireTargetPrepareCompletion: true) ||
                !tracker.IsQualifiedReady(true, true, true, requireTargetPrepareCompletion: false))
                throw new Exception("Target prepare readiness policy does not preserve opt-in behavior.");
            tracker.Feed("Core:: Stage 4 - Init existing savegame: Automation Te");
            if (tracker.TargetInitializationStarted || tracker.TargetPrepareCompleted)
                throw new Exception("Target prepare tracker accepted an incomplete log line.");
            tracker.Feed("st\r\n<Prepare>d__132:MoveNext took 96.844s.\r\n");
            tracker.Feed("Core:: Stage 4 - Init existing savegame: other-save\n");
            if (tracker.TargetInitializationStarted || tracker.TargetPrepareCompleted)
                throw new Exception("Target prepare tracker accepted background preparation after a foreign save start.");

            tracker.Feed("<Prepare>d__132:MoveNext took 2s.\n");
            if (tracker.TargetPrepareCompleted)
                throw new Exception("Target prepare tracker accepted background preparation without a target start.");

            tracker.Feed("Core:: Stage 4 - Init existing savegame C:/saves/"+identity.Id+"/backup.spz2 with mode RegularGameMode\n");
            tracker.Feed("<Prepare>d__132:MoveNext took 96.844s.\n");
            if (!tracker.TargetInitializationStarted || !tracker.TargetPrepareCompleted)
                throw new Exception("Target prepare tracker failed to accept target-scoped Prepare completion.");
            if (!tracker.IsQualifiedReady(true, true, true, requireTargetPrepareCompletion: true))
                throw new Exception("Target prepare tracker failed to qualify readiness after target Prepare completion.");

            tracker.ResetForLogRotation();
            tracker.Feed("<Prepare>d__132:MoveNext took 1s.\n");
            if (tracker.TargetInitializationStarted || tracker.TargetPrepareCompleted)
                throw new Exception("Target prepare tracker retained state across Player.log rotation.");
        }
    }
}
