using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace DS4Windows
{
    /// <summary>A background thread that runs actions one by one.</summary>
    public sealed class EventLoop
    {
        private readonly Queue<Action> queue = new Queue<Action>();
        // Someone waits for these, so they go first. Otherwise a queued action that waits for the caller would block both.
        private readonly Queue<Action> urgent = new Queue<Action>();
        private readonly Thread thread;
        private bool stopped;

        public EventLoop(string name, ThreadPriority priority)
        {
            thread = new Thread(Run) { IsBackground = true, Priority = priority, Name = name };
            thread.Start();
        }

        /// <summary>Queues the action and returns at once. After <see cref="Shutdown"/> does nothing.</summary>
        public void BeginInvoke(Action action) => Add(queue, action);

        /// <summary>Runs the action and waits for it. Its exception is thrown here.</summary>
        /// <exception cref="TaskCanceledException">The loop is stopped.</exception>
        public void Invoke(Action action)
        {
            if (Thread.CurrentThread == thread)
            {
                action();
                return;
            }

            Task task = new Task(action);
            if (!Add(urgent, task.RunSynchronously)) throw new TaskCanceledException();
            task.GetAwaiter().GetResult();
        }

        /// <summary>Finishes what is already in the queue and ends the thread.</summary>
        public void Shutdown()
        {
            lock (queue)
            {
                stopped = true;
                Monitor.Pulse(queue);
            }

            if (Thread.CurrentThread != thread) thread.Join();
        }

        private bool Add(Queue<Action> target, Action action)
        {
            lock (queue)
            {
                if (stopped) return false;
                target.Enqueue(action);
                Monitor.Pulse(queue);
                return true;
            }
        }

        private void Run()
        {
            while (true)
            {
                Action action;
                lock (queue)
                {
                    while (!urgent.TryDequeue(out action) && !queue.TryDequeue(out action))
                    {
                        if (stopped) return;
                        Monitor.Wait(queue);
                    }
                }

                action();
            }
        }
    }
}
