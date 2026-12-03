// Kings of Cricket — explicit match state machine with legal transitions.
using System;
using System.Collections.Generic;

namespace KingsOfCricket.Core
{
    public sealed class MatchStateMachine
    {
        static readonly Dictionary<MatchState, MatchState[]> Allowed = new Dictionary<MatchState, MatchState[]>
        {
            { MatchState.Created, new[] { MatchState.Toss, MatchState.Innings1 } },
            { MatchState.Toss, new[] { MatchState.Innings1 } },
            { MatchState.Innings1, new[] { MatchState.InningsBreak, MatchState.Completed } },
            { MatchState.InningsBreak, new[] { MatchState.Innings2 } },
            { MatchState.Innings2, new[] { MatchState.Completed } },
            { MatchState.Completed, new[] { MatchState.Submitting, MatchState.Finished } },
            { MatchState.Submitting, new[] { MatchState.Finished } },
            { MatchState.Finished, new MatchState[0] },
        };

        public MatchState State { get; private set; } = MatchState.Created;
        public event Action<MatchState, MatchState> Changed;

        public bool CanGo(MatchState next) => Array.IndexOf(Allowed[State], next) >= 0;

        public void Go(MatchState next)
        {
            if (!CanGo(next)) throw new InvalidOperationException($"Illegal match transition {State} -> {next}");
            var prev = State;
            State = next;
            Changed?.Invoke(prev, next);
        }
    }
}
