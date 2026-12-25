# 5. Cryptography and onions

**Abstract.** This chapter describes how a node encrypts, decrypts, signs and checks data. All of
these operations are done by the native library `libaenigma.so`, which the node calls through the
project `Enigma5.Crypto`. The chapter explains how the library is loaded and used, and gives the
exact byte formats of addresses, encrypted envelopes, signed data and onion layers. It then shows
how clients build onions and how a node removes one layer, including the checks the node makes before
it hands data to the native library. The chapter ends with how to rebuild the library.

## 5.1 Overview

Table 5.1 lists the cryptographic operations a node uses and what it uses them for.

**Table 5.1:** Cryptographic operations and where they are used.

| Operation | Algorithm | Done by | Used for |
|---|---|---|---|
| Envelope encryption | Random AES-256 key, wrapped with RSA; data encrypted with AES-256-GCM | `libaenigma.so` | Onion layers (Sections 5.4.2 and 5.4.4) |
| Signing and checking | RSA with SHA-256 | `libaenigma.so` | Sign-in (Chapter 8), network graph entries (Chapter 10), shared data (Chapter 12) |
| Hashing | SHA-256 | .NET | Addresses (Section 5.4.1), network graph version (Chapter 10) |
| Public key reading | RSA key parsing and re-encoding | .NET | Checking the form and size of every public key a caller sends (Section 5.2.3) |
| Random numbers | Operating system random source | .NET and OpenSSL | Sign-in challenges (.NET); AES keys and GCM nonces (OpenSSL) |
| Key pair creation | RSA, 4096 bits | `openssl` program | The node's own key pair (Chapter 6) |

`libaenigma.so` is built on OpenSSL. It does not set an RSA padding mode itself, so OpenSSL's
defaults apply: PKCS #1 v1.5 padding, both for wrapping the AES key and for signatures. The library
loads the OpenSSL of the system; the Debian package requires version 3.5 or later (Appendix A).

## 5.2 The native library

### 5.2.1 Loading

The prebuilt library is stored in `Enigma5.Crypto/runtimes/<platform>/native/libaenigma.so`, where
`<platform>` is `linux-amd64` or `linux-arm64`. The build copies this folder next to the program.

The class `Native` (`Enigma5.Crypto/Native.cs`) declares the library's functions with
`[LibraryImport]`. When the class is first used, it registers a resolver that looks for the library
in `runtimes/<platform>/native/` next to the program file. The platform is found by
`RuntimeHelpers.GetRuntimeIdentifier()`. Only Linux on `amd64` and `arm64` is supported. If no
path can be worked out (for example on another platform), the resolver tries to load
`libaenigma.so` by name. If the library cannot be loaded from the path, the resolver gives up, and
the runtime's own search then loads `libaenigma.so` by name from the system's normal library
paths.

The node needs version 7.2 or a later 7.x of the library, because it calls `UnsealOnionEx`, which
came with 7.2; the prebuilt files in `runtimes` are 7.2.0.

The library's functions that return a `bool` return the one-byte C++ `bool`. `Native` therefore
marshals these results as one byte (`UnmanagedType.U1`), not as a four-byte Win32 `BOOL`, which would
also read the bytes above the result.

### 5.2.2 Functions used

Table 5.2 groups the native functions the node calls.

**Table 5.2:** Native functions used by the node.

| Group | Purpose | Functions |
|---|---|---|
| Contexts | Create and free an object that holds a key and one kind of operation | `CreateAsymmetricEncryptionContext`<br>`CreateAsymmetricDecryptionContext`<br>`CreateAsymmetricDecryptionContextFromFile`<br>`CreateSignatureContext`<br>`CreateSignatureContextFromFile`<br>`CreateVerificationContext`<br>`FreeContext` |
| Operations | Encrypt, decrypt or sign; check a signature | `Run`<br>`RunVerification` |
| Onions | Remove one layer, given the onion's exact length | `UnsealOnionEx` |
| Sizes | Sizes used to check input before native calls | `GetAddressSize`<br>`GetPKeySize`<br>`GetEnvelopeSize`<br>`GetSignedDataSize`<br>`GetKernelKeyMaxSize` |
| Keyring | Store, find and remove the passphrase in the kernel keyring (Chapter 6) | `SetMasterPassphraseName`<br>`CreateMasterPassphrase`<br>`CreatePersistentMasterPassphrase`<br>`SearchMasterPassphrase`<br>`SearchPersistentMasterPassphrase`<br>`RemoveMasterPassphrase` |

### 5.2.3 Contexts and memory

Each native operation works on a *context*: a native object that holds one key and is set up for
one kind of operation. `CryptoContext` wraps the pointer to such an object. It implements
`IDisposable` and frees the native object when it is disposed, or at the latest when the garbage
collector finalizes it.

Before a context is created from key text, the text is checked: a public key is read and written
again by `NormalizePublicKey` (see below), a private key is checked by `IsValidPrivateKey`. If the
check fails, no native call is made and the context holds a null pointer; every operation on a
context with a null pointer returns `null` or `false`. The factories that open a key file
(`...FromFile`), which the node uses for its own private key, pass the path to the native library
without this check; if the library cannot read the key, the context also holds a null pointer.

A public key from a caller is read in one place and in one way (`StringExtensions.ParsePublicKey`).
The text must be a single PEM block with the label `PUBLIC KEY` and nothing but white space around
it, at most 2 048 characters long. Its content must be the DER form of one RSA key
(SubjectPublicKeyInfo) of 2 048 to 4 096 bits, with nothing after it, written exactly as an encoder
writes it. The address of the key is computed from this content (Section 5.4.1), and the native
library receives the content written out again as PEM (`NormalizePublicKey`), never the text the
caller sent. The address and every check of a signature therefore always refer to the same key.

The result of `Run` and `UnsealOnionEx` is a buffer that belongs to the context. The wrapper copies it
into a managed array right away; the buffer is freed together with the context. The node therefore
never frees a native buffer itself.

## 5.3 SealProvider

`SealProvider` (`Enigma5.Crypto/SealProvider.cs`) is the class the rest of the code uses. It
implements four interfaces, one per kind of operation, and its nested class `Factory` creates
instances for a given key.

**Table 5.3:** Interfaces of `SealProvider` and their use by the node.

| Interface | Method | Created by | Used by the node for |
|---|---|---|---|
| `IEnvelopeVerifier` | `Verify` | `Factory.CreateVerifier(publicKey)` | Checking sign-in challenges, graph entries and shared data |
| `IEnvelopeUnsealer` | `Unseal`, `UnsealOnion` | `Factory.CreateUnsealerFromFile(path, publicKey)` | Removing a layer of an onion |
| `IEnvelopeSigner` | `Sign` | `Factory.CreateSignerFromFile(path)` | Signing its own graph entry and sign-in challenges of peers |
| `IEnvelopeSealer` | `Seal` | `Factory.CreateSealer(publicKey)` | Not used by the node; used by tests |

`SealProvider` has no method that builds an onion. A node only removes layers; onions are built by
clients, with the native library (Section 5.5).

## 5.4 Data formats

The listings in this section use these symbols: `‖` joins two byte strings, `|x|` is the length of
`x` in bytes, and `N` is the size of an RSA key in bytes (512 for a 4096-bit key). All lengths are
in bytes.

### 5.4.1 Addresses

An address is derived from a public key in PEM format, as shown in Listing 5.1.

**Listing 5.1:** How an address is computed.

```text
der     = base64-decode(text between PEM header and footer)    (SubjectPublicKeyInfo)
address = lowercase-hex(SHA-256(der))                             (64 characters)
```

The code is in `CertificateHelper.GetHexAddressFromPublicKey`. An address is valid if it consists of
exactly 64 characters `a`-`f` and `0`-`9`, with nothing before or after them. Inside an onion, the next address is stored as its 32 raw bytes, not as text.

### 5.4.2 Envelopes

An *envelope* encrypts data for the owner of a public key. Listing 5.2 shows its layout.

**Listing 5.2:** Layout of an envelope for public key `pk` and plaintext `p`.

```text
k    = random AES-256 key (32 bytes)
iv   = random nonce (12 bytes)

E    = EK ‖ iv ‖ C ‖ T
EK   = RSA-encrypt(pk, k)                    |EK| = N
C    = AES-256-GCM-encrypt(k, iv, p)         |C|  = |p|
T    = GCM authentication tag                |T|  = 16

|E|  = N + 12 + |p| + 16                     overhead = N + 28
```

Decryption reverses these steps. Because GCM checks the tag, any change to an envelope makes
decryption fail.

### 5.4.3 Signed data

Signed data is the data followed by its signature, as shown in Listing 5.3.

**Listing 5.3:** Layout of signed data for private key `sk` and data `d`.

```text
S    = d ‖ sig
sig  = RSA-SHA256-sign(sk, d)                |sig| = N
d    = the first |S| - N bytes of S          (valid only if |S| > N)
```

To check `S`, the verifier needs only `S` and the public key; it takes the last `N` bytes as the
signature. `ByteArrayExtensions.GetDataFromSignature` extracts `d` in the same way.

### 5.4.4 Onion layers

An onion layer is an envelope with a length prefix. Its plaintext starts with the address of the
next stop. Listing 5.4 shows the layout.

**Listing 5.4:** Layout of one onion layer for node key `pk`, next address `a` and inner data `m`.

```text
O    = L ‖ E
L    = |E| as a 2-byte big-endian number     (so |E| <= 65 535)
E    = envelope(pk, a_raw ‖ m)               (Listing 5.2)
a_raw= the 32 raw bytes of address a
m    = the next onion layer (with its own prefix), or the final payload

overhead per layer = 2 + N + 12 + 16 + 32 = N + 62      (574 bytes for a 4096-bit key)
```

Each layer adds a fixed number of bytes. An onion therefore gets shorter by the same amount at
every node, and a node can tell from its size roughly how many layers are left. Chapter 19
discusses this.

The 2-byte prefix limits a layer to 65 535 bytes. The node accepts much less: an onion sent with
`RouteMessage2` or `RouteMessage` may be at most 16 384 base64 characters (`Constants.MaxOnionSize`), which is
12 288 bytes. This limit is sized for the largest message the Android client sends:

- a path of 6 relay nodes plus a final layer for the recipient, which the client removes itself
  with `UnsealOnion`: 7 layers of 574 bytes with 4096-bit keys;
- inside it, a signed message object of at most 5 646 bytes: 256 characters of text in the
  worst JSON encoding, a 64-character sender name, URLs with 253-character domain names, and the
  sender's 4096-bit public key and signature.

**Listing 5.4a:** How the size limits were calculated.

```text
layer overhead         = 2 + 4 096 / 8 + 12 + 16 + 32                     =     574
largest payload        = worst case of the client's signed message        =   5 646
largest onion, bytes   = 5 646 + 7 * 574                                  =   9 664
largest onion, base64  = base64 length of 9 664 bytes                     =  12 888
MaxOnionSize           = 16 KiB, the next multiple of 4 KiB               =  16 384

one onion in JSON      = 16 384 + 16 384 / 64 * (1 + 5) + 2 * 5 + 3       =  17 933
full batch in JSON     = 20 * 17 933                                      = 358 660
full RouteMessage2 page
  in JSON              = 20 * (17 933 + 58)                               = 359 820
SignalRMaximumReceiveMessageSize
                       = 356 KiB                                          = 364 544
```

The two limits are plain values in `Constants.cs`; the listing shows where they come from. The line
"one onion in JSON" is the size of an onion of ciphertext when a serializer escapes every character
it may escape. In ciphertext, each of the 64 characters of base64 makes up about 1/64 of the text. A serializer may write `/` as `\/` (one byte more)
and `+` as `\u002B` (five bytes more), and each of the up to two `=` at the end as `\u003D`; the
quotes and the comma of a payload are three more bytes. In a `RouteMessage2` page, each message
also has its property names and its `uuid`, `{"payload":`, `,"uuid":"` with 36 characters and `"}`:
58 more bytes, none of which needs escaping. These figures are expected sizes for ciphertext, not a
bound: an accepted payload made mostly of `+` or `/` would grow much more when escaped, and a call
with such payloads can exceed the hub's limit (Chapter 7). The serializer is the sender's. The
largest accepted public key
(`MaxPublicKeySize`) is 4 096 bits, so no accepted key is larger than the one these limits were
calculated for.

Such an onion is at most 9 664 bytes, or 12 888 base64 characters, so the limit leaves about 27%
of room. Chapter 7 describes the check and the matching size limit of the hub.

## 5.5 Building an onion

A node never builds an onion, and `Enigma5.Crypto` does not import the function for it. Clients
build onions with the function `SealOnion` of the native library. It is described here because
its result is what a node receives. In this repository only the tool that creates the stored
onions of the tests calls it (`Enigma5.Tests.DataGenerator`, Chapter 21).

`SealOnion` takes the payload, a list of public keys and a list of addresses of the same length,
and builds the onion from the inside out. In each step it wraps the result of the previous step.
The first entries of the lists therefore make the innermost layer.

**Listing 5.5:** How the arguments of the native function `SealOnion` relate to Listing 1.1.

```text
path (n_1, ..., n_k), recipient r, payload m

keys      = [ pk(n_k),  pk(n_(k-1)),  ...,  pk(n_1) ]
addresses = [ a(r),     a(n_k),       ...,  a(n_2)  ]

result    = O_1   (raw bytes and their length; the caller encodes them in base64)
```

The caller must make sure that both lists have the same length, that every key is a PEM public key
and that every address is valid. The native function trusts its input.

## 5.6 Removing a layer

`SealProvider.UnsealOnion` removes one layer with `UnsealOnionEx`, which takes the onion's length.
The library accepts the onion only if its 2-byte length prefix matches that length exactly, so a
truncated, padded or forged onion is refused without being read past its end. The opened layer is
the sender's to fill, so the wrapper still checks that it holds the next address.

**Listing 5.6:** Steps of `UnsealOnion` for a base64 onion `s`.

```text
1. O = base64-decode(s)
2. P = native UnsealOnionEx(O, |O|)     (fails unless the first 2 bytes, as a big-endian number,
                                         are |O| - 2; decrypts; fails if the GCM tag is wrong)
3. reject if |P| < 32                    (too short to hold the next address)
4. next    = lowercase-hex(first 32 bytes of P)
   content = the rest of P
```

The same idea protects the other operations. Table 5.4 lists all checks made before native calls.

**Table 5.4:** Input checks made before native calls.

| Method | Check | Size used |
|---|---|---|
| `UnsealOnion` | Step 3 of Listing 5.6, after the library's own length check | `GetAddressSize() = 32` |
| `Unseal` | Input longer than `N + 28` | `GetEnvelopeSize(0, pk)` |
| `Verify` | Input longer than `N` (at least one byte of data plus a signature) | `GetSignedDataSize(0, pk) = N` |

The sizes for `Unseal` and `Verify` come from the public key given to the factory. For decryptors,
the node passes its own public key, because a decryptor is created from a private key file. If that
key is missing or invalid, the sizes are `-1` and these two checks fail, so no data reaches the
native library. `UnsealOnion` does not use these sizes: it passes the onion to the library whenever
the context is not empty, and the library checks the length itself. `Sign` makes no size check.

## 5.7 Canonical JSON

Some signed data is JSON: the neighborhood of a network graph entry (Chapter 10). To sign and check
the same bytes on every node, the JSON must always be written the same way.
`ObjectExtensions.CanonicallySerialize` does this in two steps. It first serializes the object with
`System.Text.Json`, leaving out `null` values and keeping the .NET property names. It then rewrites
the text in the canonical form of RFC 8785 (fixed key order, fixed number format, no extra spaces).
The result is signed as ASCII bytes.

## 5.8 Rebuilding the native library

The source of the library is the git submodule `Libaenigma7`. The script
`Enigma5.Scripts/build-libs.sh` builds it for the current machine and for `arm64`, and copies the
results into `Enigma5.Crypto/runtimes/`. The required packages are listed in
[`README.md`](../README.md). Rebuilding is only needed after changes to the library; the prebuilt
files in the repository are used otherwise.

## 5.9 Summary

All encryption, decryption, signing and signature checking is done by `libaenigma.so`, which is
loaded from the `runtimes` folder next to the program. `SealProvider` wraps it with four interfaces
and checks input sizes where the library relies on them; for onions, the library checks the length
itself. The node needs libaenigma 7.2 or a later 7.x.
An address is the SHA-256 hash of a public key. An envelope is an RSA-wrapped AES-256-GCM
encryption with `N + 28` bytes of overhead. Signed data is the data followed by an `N`-byte
signature. An onion layer is an envelope with a 2-byte length prefix, whose plaintext starts with
the 32-byte next address. Removing a layer is the most expensive step of routing, and it runs in
parallel for different onions.
