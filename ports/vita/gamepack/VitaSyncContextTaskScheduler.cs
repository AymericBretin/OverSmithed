using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Radical
{
    public sealed class VitaSyncContextTaskScheduler : TaskScheduler
    {
        private readonly SynchronizationContext context;

        private VitaSyncContextTaskScheduler(SynchronizationContext context)
        {
            this.context = context;
        }

        public static TaskScheduler Capture()
        {
            SynchronizationContext current = SynchronizationContext.Current;
            if (current == null)
                throw new InvalidOperationException("No current synchronization context can schedule this task.");
            return new VitaSyncContextTaskScheduler(current);
        }

        public override int MaximumConcurrencyLevel { get { return 1; } }

        protected override void QueueTask(Task task)
        {
            context.Post(Execute, task);
        }

        private void Execute(object state)
        {
            TryExecuteTask((Task)state);
        }

        protected override bool TryExecuteTaskInline(Task task, bool previouslyQueued)
        {
            return SynchronizationContext.Current == context && TryExecuteTask(task);
        }

        protected override bool TryDequeue(Task task) { return false; }
        protected override IEnumerable<Task> GetScheduledTasks() { return null; }
    }
}
