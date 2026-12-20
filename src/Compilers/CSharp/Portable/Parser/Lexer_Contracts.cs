// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CodeAnalysis.CSharp.Syntax.InternalSyntax
{
    internal partial class Lexer
    {
        /// <summary>
        /// Consumes the rest of <c>==&gt;</c> or <c>&lt;==&gt;</c>, whose first character was already consumed. Neither
        /// sequence occurs in valid C#, and neither is recognized unless contracts are enabled.
        /// </summary>
        private bool TryAdvanceContractOperator(string rest)
        {
            for (int i = 0; i < rest.Length; i++)
            {
                if (TextWindow.PeekChar(i) != rest[i])
                    return false;
            }

            if (!_options.IsFeatureEnabled(MessageID.IDS_FeatureContracts))
                return false;

            TextWindow.AdvanceChar(rest.Length);
            return true;
        }
    }
}
