namespace Studio.Validation
{
    // How a movement of the face was matched. The panel finds the words for it.
    public enum MapState { None, Unsupported, SwitchedOff, Missing, Ambiguous, Duplicate, Animator, NoTravel, EyeBone, BothOnly, JawOnly, Shape }

    public readonly struct Mapping
    {
        public readonly MapState State;
        // The shape that moves, when there is one.
        public readonly string Name;
        // Matched by a similar name.
        public readonly bool Close;

        Mapping(MapState state, string name, bool close) => (State, Name, Close) = (state, name, close);

        public static implicit operator Mapping(MapState state) => new Mapping(state, null, false);
        public static Mapping To(string name, bool close = false) => new Mapping(MapState.Shape, name, close);
        public Mapping And(string more) => new Mapping(State, Name + more, Close);
        public override string ToString() => State == MapState.Shape ? (Close ? "Approx. " : "") + Name : State.ToString();
    }
}
