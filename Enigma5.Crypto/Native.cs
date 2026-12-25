/*
    Aenigma - Federated messaging system
    Copyright © 2023-2026 Romulus-Emanuel Ruja <romulus.ruja@aenigma.ro>

    This file is part of Aenigma project.

    Aenigma is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    Aenigma is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with Aenigma.  If not, see <https://www.gnu.org/licenses/>.
*/

using System.Reflection;
using System.Runtime.InteropServices;
using Enigma5.App.Common.Utils;

namespace Enigma5.Crypto;

internal static partial class Native
{
    private static readonly List<string> Libs = [App.Common.Constants.Libaenigma];

    // libaenigma's bool is the one-byte C++ bool, so functions that return it are marshalled as U1: as a four-byte
    // Win32 BOOL, the bytes above the result would be read as well, and a false result could be read as true.

    static Native()
    {
        NativeLibrary.SetDllImportResolver(typeof(Native).Assembly, ImportResolver);
    }

    private static IntPtr ImportResolver(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    => Libs.Contains(libraryName)
    && NativeLibrary.TryLoad(RuntimeHelpers.ResolveNativeLibraryPath(libraryName) ?? App.Common.Constants.Libaenigma, out nint libHandle)
    ? libHandle
    : IntPtr.Zero;

    [LibraryImport(App.Common.Constants.Libaenigma)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SetMasterPassphraseName([MarshalAs(UnmanagedType.LPStr)] string name);

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial int SearchPersistentMasterPassphrase();

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial int SearchMasterPassphrase();

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial int CreateMasterPassphrase([In] byte[] passphrase);

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial int CreatePersistentMasterPassphrase([In] byte[] passphrase);

    [LibraryImport(App.Common.Constants.Libaenigma)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool RemoveMasterPassphrase();

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial int GetPKeySize([MarshalAs(UnmanagedType.LPStr)] string publicKey);

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial int GetAddressSize();

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial int GetEnvelopeSize(uint plaintextLen, [MarshalAs(UnmanagedType.LPStr)] string publicKey);

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial int GetSignedDataSize(uint dataSize, [MarshalAs(UnmanagedType.LPStr)] string publicKey);

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial int GetKernelKeyMaxSize();

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial IntPtr CreateAsymmetricEncryptionContext([MarshalAs(UnmanagedType.LPStr)] string publicKey);

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial IntPtr CreateAsymmetricDecryptionContext([MarshalAs(UnmanagedType.LPStr)] string privateKey, [In] byte[]? passphrase);

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial IntPtr CreateAsymmetricDecryptionContextFromFile([MarshalAs(UnmanagedType.LPStr)] string path, [In] byte[]? passphrase);

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial IntPtr CreateSignatureContext([MarshalAs(UnmanagedType.LPStr)] string privateKey, [In] byte[]? passphrase);

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial IntPtr CreateSignatureContextFromFile([MarshalAs(UnmanagedType.LPStr)] string path, [In] byte[]? passphrase);

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial IntPtr CreateVerificationContext([MarshalAs(UnmanagedType.LPStr)] string publicKey);

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial void FreeContext(IntPtr ctx);

    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial IntPtr Run(IntPtr ctx, [In] byte[] inData, uint inLen, out int outLen);

    [LibraryImport(App.Common.Constants.Libaenigma)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool RunVerification(IntPtr ctx, [In] byte[] ciphertext, uint ciphertextLen);

    // onionLen must be the onion's exact length: libaenigma refuses truncated, padded or forged onions (7.2).
    [LibraryImport(App.Common.Constants.Libaenigma)]
    internal static partial IntPtr UnsealOnionEx(IntPtr ctx, [In] byte[] onion, uint onionLen, out int outLen);
}
