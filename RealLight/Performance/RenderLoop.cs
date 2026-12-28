namespace RealLight.Performance
{
    /// <summary>
    /// The game's render loop, RenderManager.LateUpdate, told apart from the rest of the frame: a prefix and a
    /// postfix (PerfPatcher) that open and close the features drawing inside it. The game's near props and trees
    /// are taken in between; their batches and instanced draws go out in the postfix.
    /// </summary>
    public static class RenderLoop
    {
        /// <summary>Both are in place (PerfPatcher): without them nothing collected in the loop would ever be drawn.</summary>
        public static bool Hooked;

        public static void Prefix()
        {
            DetailGate.BeginLoop();
            ShadowBudget.BeginLoop();
            PropBatcher.BeginLoop();
            TreeInstancer.BeginLoop();
        }

        public static void Postfix()
        {
            PropBatcher.EndLoop();
            TreeInstancer.EndLoop();
            DetailGate.EndLoop();
        }
    }
}
