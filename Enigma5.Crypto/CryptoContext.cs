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

using Enigma5.App.Common.Extensions;

namespace Enigma5.Crypto;

internal sealed class CryptoContext : IDisposable
{
    private bool disposed = false;

    private IntPtr handle;

    private CryptoContext(IntPtr handle)
    {
        this.handle = handle;
    }

    ~CryptoContext()
    {
        Dispose(false);
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    public bool IsNull => handle == IntPtr.Zero;

    private void Dispose(bool disposing)
    {
        if (!disposed)
        {
            if (disposing)
            {
            }

            Native.FreeContext(handle);
            handle = IntPtr.Zero;

            disposed = true;
        }
    }

    public static implicit operator IntPtr(CryptoContext envelopeContext)
    {
        return envelopeContext.handle;
    }

    internal static class Factory
    {
        // The native library never receives the text of a public key as a caller sent it, only its normalized form.
        public static CryptoContext CreateAsymmetricEncryptionContext(string publicKey)
        => new(publicKey.NormalizePublicKey() is string normalized ? Native.CreateAsymmetricEncryptionContext(normalized) : IntPtr.Zero);

        // libaenigma reads a passphrase up to its zero byte, so it gets a zero-terminated copy, cleared after the call.
        // Without a passphrase (null), the library uses the master passphrase.
        private static IntPtr WithPassphrase(byte[]? passphrase, Func<byte[]?, IntPtr> create)
        => passphrase is null ? create(null) : passphrase.WithZeroTerminatedCopy(create);

        public static CryptoContext CreateAsymmetricDecryptionContext(string privateKey, byte[]? passphrase)
        => new(privateKey.IsValidPrivateKey() ? WithPassphrase(passphrase, terminated => Native.CreateAsymmetricDecryptionContext(privateKey, terminated)) : IntPtr.Zero);

        public static CryptoContext CreateAsymmetricDecryptionContextFromFile(string path, byte[]? passphrase)
        => new(WithPassphrase(passphrase, terminated => Native.CreateAsymmetricDecryptionContextFromFile(path, terminated)));

        public static CryptoContext CreateSignatureContext(string privateKey, byte[]? passphrase)
        => new(privateKey.IsValidPrivateKey() ? WithPassphrase(passphrase, terminated => Native.CreateSignatureContext(privateKey, terminated)) : IntPtr.Zero);

        public static CryptoContext CreateSignatureContextFromFile(string path, byte[]? passphrase)
        => new(WithPassphrase(passphrase, terminated => Native.CreateSignatureContextFromFile(path, terminated)));


        public static CryptoContext CreateSignatureVerificationContext(string publicKey)
        => new(publicKey.NormalizePublicKey() is string normalized ? Native.CreateVerificationContext(normalized) : IntPtr.Zero);
    }
}
