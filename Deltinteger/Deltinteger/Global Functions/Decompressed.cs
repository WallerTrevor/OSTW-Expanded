using Deltin.Deltinteger.Parse;

namespace Deltin.Deltinteger.GlobalFunctions
{
    partial class GlobalFunctions
    {
        /// <summary>Decompressed(): true once every @Compressed variable is decompressed (Compression.cs).</summary>
        public static FuncMethod Decompressed(DeltinScript deltinScript) => new FuncMethodBuilder()
        {
            Name = "Decompressed",
            Documentation = "True once every @Compressed variable is decompressed. Their arrays are decompressed at the start of the game, one string a tick, "
                + "so rules that run at the start wait for it, as in WaitUntil(Decompressed(), 99999) or a rule's if (Decompressed()). True when nothing is compressed.",
            ReturnType = deltinScript.Types.Boolean(),
            Action = (actionSet, methodCall) => actionSet.DeltinScript.GetComponent<CompressedVariables>().Ready()
        };
    }
}
