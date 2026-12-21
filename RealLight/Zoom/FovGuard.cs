namespace RealLight.Zoom
{
    /// <summary>
    /// PURE. With Light and Shade switched off the camera has the game's own field of view again, but whatever kept the
    /// camera's while the mod was on can still bring OURS back: the game's cinematic camera (kept at its start, written at
    /// its end, by ESC), First Person Camera (the same), a position ACME saved. Nothing would then put it right (a player,
    /// 2026-12: "when I turn off Light and Shade ... press ESC to exit, the adjusted FOV ... returns"; which of them it was is
    /// not known). So: our very field of view on the camera while the mod is off goes back to the game's. Any other
    /// is another mod's or the player's, and is left alone.
    /// </summary>
    internal sealed class FovGuard
    {
        /// <summary>Two fields of view closer than this are the same, degrees.</summary>
        public const float Same = 0.05f;

        /// <summary>Written back this many frames in a row, it is a mod holding the camera, not one that brought ours back once.</summary>
        public const int MostInARow = 5;

        private int _inARow;

        /// <summary>One frame with the mod off: true = put the game's own field of view back.</summary>
        /// <param name="camera">The camera's field of view now.</param>
        /// <param name="game">The game's own.</param>
        /// <param name="ours">The camera's is one Light and Shade draws from its settings.</param>
        public bool PutBack(float camera, float game, bool ours)
        {
            float apart = camera - game;
            if (!ours || float.IsNaN(game) || (apart < Same && apart > -Same))
            {
                _inARow = 0;
                return false;
            }

            if (_inARow >= MostInARow)
                return false;

            _inARow++;
            return true;
        }

        /// <summary>The first frame of a run: the one worth a line in the log.</summary>
        public bool First
        {
            get { return _inARow == 1; }
        }

        public void Reset()
        {
            _inARow = 0;
        }
    }
}
