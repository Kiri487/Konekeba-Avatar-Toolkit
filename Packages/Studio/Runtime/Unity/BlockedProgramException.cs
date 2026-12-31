using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace Studio.Validation
{
    // Windows or a virus scanner refused to run one of the programs that come with the package.
    public sealed class BlockedProgramException : Exception
    {
        // Win32 codes: virus found, unwanted file removed, forbidden by policy, then those of Smart App Control and App Control.
        static readonly int[] Codes = { 225, 226, 1260, 4551, 4556, 4557, 4558, 4559, 4580, 4581 };

        public BlockedProgramException(Exception inner) : base("Blocked by Windows", inner) { }

        // Also finds the code in what a program wrote about a library that it could not load.
        public static bool Caused(Exception exception, IEnumerable<string> notes = null)
        {
            for (var e = exception; e != null; e = e.InnerException)
                if (e is BlockedProgramException || (e is Win32Exception w && Codes.Contains(w.NativeErrorCode))) return true;
            return notes != null && notes.Any(n => Codes.Any(c => n.IndexOf("0x8007" + c.ToString("X4"), StringComparison.OrdinalIgnoreCase) >= 0));
        }

        // The trackers pass on only the kind of an error.
        public static bool Named(string error) => error != null && error.EndsWith(nameof(BlockedProgramException), StringComparison.Ordinal);
    }
}
