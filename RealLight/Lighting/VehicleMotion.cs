using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// Where each vehicle drawn this frame stands and stood, for the anti-aliasing that blends frames (FSR 3.1). The game's vehicle
    /// shaders write no motion vectors, so a moving car was blended with the road it had covered: its trail (2026-12-20). The cars are
    /// not drawn again: TaaEffect draws one box a moving vehicle, all in one call, over FSR's motion input, and a pixel whose
    /// depth puts it inside a box takes that vehicle's motion (RealLight/FsrInputs pass 1). Vehicles standing still, and all of them
    /// while the game is paused, are not listed: they keep the camera's motion, and their smoothing.
    /// </summary>
    public static class VehicleMotion
    {
        /// <summary>A moving vehicle as the shader reads it (80 bytes); the two places from the camera of their own frame.</summary>
        public struct Box
        {
            public Vector3 Centre, Extent;
            public Vector3 At, Before;
            public Quaternion Turn, TurnBefore;
        }

        public const int Stride = 80;

        /// <summary>More than are ever near: past it the rest keep the camera's motion.</summary>
        public const int Most = 4096;

        private const int Ids = 65536; // mods raise the game's 16384

        // A jump this long between two frames is no drive (an id given to a new vehicle, a teleport).
        private const float Jump = 40f;

        /// <summary>FSR is drawing: nobody else reads this, and nothing is kept for nobody.</summary>
        public static bool Wanted;

        /// <summary>The frame the list is of; a second render of the same frame sees no motion.</summary>
        public static int Frame { get; private set; }

        public static int Count { get; private set; }

        private static Vector3[] _at;
        private static Quaternion[] _turn;
        private static int[] _seen;
        private static Box[] _boxes = new Box[256], _out = new Box[256];

        /// <summary>A vehicle drawn at a frame, its box in its own space.</summary>
        public static void Add(int frame, int id, Vector3 at, Quaternion turn, Vector3 centre, Vector3 extent)
        {
            if (id <= 0 || id >= Ids)
                return;
            if (_at == null)
            {
                _at = new Vector3[Ids];
                _turn = new Quaternion[Ids];
                _seen = new int[Ids];
            }

            if (frame != Frame)
            {
                Frame = frame;
                Count = 0;
            }

            int seen = _seen[id];
            if (seen == frame)
                return;
            Vector3 before = _at[id];
            Quaternion turnBefore = _turn[id];
            _seen[id] = frame;
            _at[id] = at;
            _turn[id] = turn;
            if (seen == 0 || seen != frame - 1 || Count >= Most)
                return;
            float moved = (at - before).sqrMagnitude;
            float turned = Mathf.Abs(turn.x - turnBefore.x) + Mathf.Abs(turn.y - turnBefore.y) + Mathf.Abs(turn.z - turnBefore.z) + Mathf.Abs(turn.w - turnBefore.w);
            if (moved > Jump * Jump || (moved < 1e-7f && turned < 1e-5f))
                return;

            if (Count == _boxes.Length)
                System.Array.Resize(ref _boxes, _boxes.Length * 2);
            _boxes[Count].Centre = centre;
            _boxes[Count].Extent = extent;
            _boxes[Count].At = at;
            _boxes[Count].Before = before;
            _boxes[Count].Turn = turn;
            _boxes[Count].TurnBefore = turnBefore;
            Count++;
        }

        /// <summary>The list with each place measured from the camera that saw it (a map's width from its centre, a float is too coarse).</summary>
        public static Box[] From(Vector3 camera, Vector3 cameraBefore)
        {
            if (_out.Length < _boxes.Length)
                _out = new Box[_boxes.Length];
            for (int i = 0; i < Count; i++)
            {
                _out[i] = _boxes[i];
                _out[i].At -= camera;
                _out[i].Before -= cameraBefore;
            }

            return _out;
        }

        /// <summary>The city is gone.</summary>
        public static void Forget()
        {
            _at = null;
            _turn = null;
            _seen = null;
            Count = 0;
        }
    }
}
