using System;
using System.Collections.Concurrent;
using Autodesk.Revit.UI;

namespace SectionBoxManager.Services
{
    /// <summary>
    /// Generic IExternalEventHandler used to run API-touching work on
    /// Revit's main thread from modeless UI (the dockable navigator panel).
    ///
    /// WPF code cannot call the Revit API directly — the API only accepts
    /// calls from its own thread inside an ExternalEvent or Command.
    /// Callers queue an <see cref="Action{UIApplication}"/> via
    /// <see cref="Enqueue"/> and Revit invokes each one in turn on the
    /// API thread when it reaches an idle state.
    /// </summary>
    public class RevitEventHandler : IExternalEventHandler
    {
        private readonly ConcurrentQueue<Action<UIApplication>> _queue = new();

        public ExternalEvent ExternalEvent { get; }

        public RevitEventHandler()
        {
            ExternalEvent = ExternalEvent.Create(this);
        }

        /// <summary>
        /// Queue an action and raise the external event. Revit will run the
        /// action on the API thread at its next idle tick. Multiple calls
        /// queue up and run in order.
        /// </summary>
        public void Enqueue(Action<UIApplication> action)
        {
            if (action == null) return;
            _queue.Enqueue(action);
            ExternalEvent.Raise();
        }

        public void Execute(UIApplication app)
        {
            while (_queue.TryDequeue(out var action))
            {
                try { action(app); }
                catch (Exception ex)
                {
                    Log.Error("RevitEventHandler: queued action failed.", ex);
                    TaskDialog.Show("SBM", $"Navigator action failed:\n{ex.Message}");
                }
            }
        }

        public string GetName() => "SBM Revit Event Handler";
    }
}
