## Aenigma - Federated Messaging System

![Status](https://img.shields.io/badge/status-active-brightgreen)
![OpenSSL](https://img.shields.io/badge/openssl-%3E%3D%203.5-blue)
![Platform](https://img.shields.io/badge/platform-linux%20amd64%20%7C%20arm64-lightgrey)
[![Build and test](https://github.com/m3sserschmitt/aenigma5/actions/workflows/build-and-test.yml/badge.svg)](https://github.com/m3sserschmitt/aenigma5/actions/workflows/build-and-test.yml)

Aenigma is a federated messaging system: separately run nodes pass onion-encrypted messages on
behalf of clients. This repository holds the node.

### Running a node

A node can be deployed without building it from source:

- **Debian packages:** see the [instructions for the packages](https://github.com/m3sserschmitt/aenigma-packages/blob/gh-pages/README.md).
- **Virtual machine images:** see the [instructions for the images](https://github.com/m3sserschmitt/aenigma-boxes/blob/gh-pages/README.md).

### Client app

The Aenigma Android app is available on
[Google Play](https://play.google.com/store/apps/details?id=ro.aenigma) and as an
[APK file](https://github.com/m3sserschmitt/aenigma-android/releases/latest/download/aenigma.apk).

### Documentation

- [`API.md`](API.md): the HTTP endpoints of a node.
- [`SIGNALR_API.md`](SIGNALR_API.md): the hub methods.
- [`Enigma5.Docs`](Enigma5.Docs/README.md): the technical documentation of the node.

### Getting Started

These instructions will get you a copy of the project up and running on your local machine,
built from source.

### Prerequisites

This project is intended for Linux operating systems. This document describes the
installation process for Debian/Ubuntu distro. You need `OpenSSL` library and `.NET10`
to be installed on your machine. Checkout [OpenSSL](https://www.openssl.org/) for
details about installation process or use the version provided by the package manager.
You can follow the instructions
[here](https://learn.microsoft.com/en-us/dotnet/core/install/linux-scripted-manual#scripted-install)
for .NET installation.

__Important note:__ *Relative paths are relative to the root of your local repository.*

### Building the source code

You need a copy of the source code. Clone the repository using git:

```bash
git clone https://github.com/m3sserschmitt/aenigma5.git --recursive
cd aenigma5
```

(__*Optional step*__)
This project make use of prebuilt native libraries required to facilitate cryptographic
operations. These are located into `./Enigma5.Crypto/runtimes` directory. Build
workflow for these libraries is automated by `build-libs.sh` script located into
`./Enigma5.Scripts`. So, if you want to rebuild the libraries by yourself:

```bash
cd ./Enigma5.Scripts

sudo apt-get update
sudo apt-get install openssl cmake g++ libssl-dev libkeyutils-dev

# build-libs.sh also cross-compiles for arm64 (Debian; on Ubuntu, see the libaenigma README)
sudo dpkg --add-architecture arm64
sudo apt-get update
sudo apt-get install gcc-aarch64-linux-gnu g++-aarch64-linux-gnu libssl-dev:arm64 libkeyutils-dev:arm64

./build-libs.sh
cd ..
```

On Ubuntu, the arm64 packages come from a separate archive; the steps are in
[`Libaenigma7/README.md`](./Libaenigma7/README.md).

Now the application can be compiled and launched from `./Enigma5.App` directory.

```bash
cd ./Enigma5.App
dotnet build
dotnet run --no-build
```

Open you browser and try to access [http://localhost:8080/info](http://localhost:8080/info)
and [http://localhost:8081/dashboard](http://localhost:8081/dashboard). You should expect
`200 OK` for both of them.

### Running the tests

The automated tests are run from the root of the repository:

```bash
dotnet test enigma5.sln
```

The integration tests start real nodes as separate processes on free ports of the loopback
address; nothing else has to be set up. To collect code coverage as well:

```bash
dotnet test enigma5.sln --settings coverage.runsettings --collect "XPlat Code Coverage"
```

## Configuration

### Dev encryption keys

(__*Optional step*__) This app requires a public/private key pair in order to run.
When the app starts for the first time, it will generate `public-key.pem`
and `private-key.pem` into `./Enigma5.App` directory. You can regenerate the keys
using `genkeys-dev.sh` script located into `./Enigma5.Scripts` directory:

```bash
cd ./Enigma5.Scripts
./genkeys-dev.sh
```

### App settings

Depending on your environment, you might want to change the default configuration
values within `./Enigma5.App/appsettings.json`. Let's walk through the file and
explain all sections. A setting that is missing takes the default given below; a value that
cannot be read is replaced by that default, and the log shows a warning naming the setting.

```json
"ConnectionStrings": {
    "DbConnectionString": "data source=aenigmaDb.sqlite"
}
```

This section indicates the location of the database. By default the database will be
located into `./Enigma5.App` directory.

---


```json
"DbProvider": "Sqlite"
```

This value controls what db provider will be used to access the database. For now
only `Sqlite` is accepted.

---


```json
"Kestrel": {
    "EndPoints": {
      "Http": {
        "Url": "http://127.0.0.1:8080"
      },
      "HttpControl": {
        "Url": "http://127.0.0.1:8081"
      }
    }
  }
```

These two endpoints will be exposed by default. Here we can define other endpoints
and with the help of `HttpBlacklists` and `HubBlacklists` sections below we can
configure granular access to the [API](./API.md).

---

```json
"HttpBlacklists": [
    {
      "Endpoint": "http://127.0.0.1:8080",
      "Items": [
        {
          "Path": "/Dashboard",
          "Methods": [
            "GET"
          ]
        },
        {
          "Path": "/_blazor",
          "Methods": [
            "GET",
            "POST"
          ]
        },
        {
          "Path": "/Jobs",
          "Methods": [
            "GET",
            "POST"
          ]
        }
      ]
    }
  ]
```

As the name suggests, this section can be used to effectively block access to a specific
API path on a given endpoint. In this default configuration `GET /Dashboard` http
requests, and the `/_blazor` connection the dashboard page uses, will be blocked on
`http://127.0.0.1:8080`. The `/Jobs` rule blocks the background jobs page, which exists only
when the app runs in the `Development` environment (`run-dev.sh`), where it can be opened at
[http://localhost:8081/Jobs](http://localhost:8081/Jobs). Similarly we can define other rules
and control who can access what. The `Endpoint` must be written with an IP address (not a host name such as
`localhost`), otherwise the rule never applies and a warning is logged at startup. `0.0.0.0` and `[::]`
stand for every address on their port, and every list that matches an endpoint applies. A warning is
also logged when a list covers only part of the endpoint it should protect, for example a list for
`127.0.0.1:8080` while the node listens on `0.0.0.0:8080`.

---

```json
"HubBlacklists": [
    {
      "Endpoint": "http://127.0.0.1:8080",
      "Items": [
        {
          "Methods": [
            "TriggerBroadcast"
          ]
        }
      ]
    }
  ]
```

Same blacklist behavior as explained in `HttpBlacklists` but this time applied to the
[SignalR API](./SIGNALR_API.md) hub methods.

---

```json
"OnionService": null
```

Can be used to make local onion service address visible to others accessing the API.
This property is useful when setting up federation as others might want to connect to your
local instance through TOR. For a single app instance running in isolation it is of no
use and can be null. When onion services are available this property should hold values like
`http://brave4u7jddbv7cyviptqjc7jusxh72uik7zt6adtckl5f4nwy2v72qd.onion`. `http` scheme is
required because it controls how other peers will connect to your local instance.

---

```json
"Socks5Proxy": "socks5://127.0.0.1:9050"
```

This property is used to configure local address for listening socks5 TOR proxy. The
network bridge uses the proxy only to connect to peers whose host is a `.onion` address;
peers with any other host are reached directly. When the property is missing, null or
empty, the default `socks5://127.0.0.1:9050` is used; the proxy cannot be turned off,
since an onion address can only be reached through Tor. A node without onion peers does
not use it.

---

```json
"KeySource": "File"
```

This property controls the location from which the keys will be retrieved. Valid values
are at this point are `File` (local filesystem) and `Azure`. With `Azure`, only the public
key is read from Azure Key Vault; the private key is still read from the file at
`PrivateKeyPath`. The Azure key source is only partly implemented and planned for removal.

---

```json
"PassphraseSource": "Dashboard"
```

This property controls the location from which the private key protection
passphrase (for passphrase protected private keys) will be retrieved. Valid
values are `Dashboard` ([http://localhost:8081/dashboard](http://localhost:8081/dashboard)
by default), `Azure` (Azure Key Vault), `Keyboard` (prompted in terminal).

---

```json
"AzureVaultUrl": null
```
Url of the Azure Key Vault containing the keys and/or protection passphrase. You have
to use Key Vault Secrets to store the data. Can be null when not using Azure Key
Vault to store secrets.

---

```json
"PrivateKeyPath": "private-key.pem"
```

Private key path on the local filesystem, for both key sources. By default the private key will be retrieved
from `./Enigma5.App` directory.

```json
"PublicKeyPath": "public-key.pem"
```

Same as `PrivateKeyPath`.

---

```json
"PassphrasePath": null
```

When using Azure Key Vault to store secrets, this property can be used to specify the name
of Key Vault secret holding the private key protection passphrase. Otherwise it is of no
use and can be null.

```json
"PassphrasePersistence": "Persistent"
```

This property controls for how long the private key protection passphrase is kept. In both
modes it is kept in the kernel keyring (Kernel Key Retention System); the node itself keeps only
short-lived copies, made while the key is unlocked (Enigma5.Docs, Chapter 6):
`Ephemeral` uses the keyring of the node's key thread, so the passphrase is needed again at
every restart, and `Persistent` uses the user's persistent keyring, so the passphrase survives
restarts.

---

```json
"WebContentDirectory": "./"
```

This property controls where user uploaded web content via the [API](./API.md) will be saved. By default
all the files will be saved into `./Enigma5.App` directory.

---

```json
"MessageRetentionPeriod": "14.00:00:00"
```

Controls for how long the undelivered messages will be retained in database until
permanently deleted. Default is 14 days.

---

```json
"SentMessageRetentionPeriod": "14.00:00:00"
```

Controls for how long delivered messages are kept in the database before they are permanently
deleted. The content of a message is removed as soon as it is delivered; what is kept is its
identifier, so that a copy that arrives again later is recognized and not delivered twice. The
default is 14 days, as long as an undelivered message may be kept.

---

```json
"SharedDataRetentionPeriod": "14.00:00:00"
```

Controls for how long shared data will be retained in database until permanently deleted.
Default is 14 days.

---

```json
"FilesRetentionPeriod": "03.00:00:00"
```

Controls for how long uploaded files will be retained until permanently deleted. Default is
3 days.

---

```json
"SharedDataMaxSize": 16384
```

Controls the maximum size in bytes of the whole request body that uploads shared data. The body
also holds the public key and the base64-encoded signed data, so with a 4096-bit key about 11 KB
of data fit in the default of 16KB.

---

```json
"SharedFileMaxSize": 67108864
```

Controls the maximum size in bytes that will be accepted for uploaded files. Default is
64 MB.

---

```json
"Hostname": null
```

Can be used to allow others to access the local [API](./API.md) through your custom domain.
This property is useful when setting up federation as others might want to connect to your
local instance. For a single app instance running in isolation it is of no
use and can be null. When using a custom domain and you want to make the local instance
available over internet, this property should hold values like
`https://your-custom-domain/`. `https` or `http` scheme is required in order to make clear
to others how they should connect to your local instance.

---

```json
"VertexLifetime": "00:30:00"
```

Controls for how long a node will be retained in local graph after its last update. When
setting up federation, every instance keeps a local ledger containing information about
every other node in the network. Every node in the network should also share their own
information with their neighbors. When a specific node stops sending information into
the network we should erase its info from the local ledger after a certain period
of inactivity. When running an isolated instance, this property is of no use. Default
is 30 minutes. Keep it well above 10 minutes: neighbors refresh their information only
about every 10 minutes.

---

```json
"UnlistedVertexGracePeriod": "00:06:00"
```

How long a node is kept in the local graph when no other node lists it as a neighbor,
for example because it has left the network. A short grace period is needed because
information about distant nodes arrives piece by piece. It should be shorter than
`VertexLifetime` and longer than about a minute. Default is 6 minutes.

---

```json
"Network": {
    "DelayBetweenConnectionRetries": 3000
}
```

Controls the delay between peer connection retries.

---

```json
"Serilog": {
    "MinimumLevel": {
      "Default": "Debug",
      "Override": {
        "Microsoft": "Warning",
        "Microsoft.AspNetCore.Hosting.Diagnostics": "Error",
        "Microsoft.Hosting.Lifetime": "Warning"
      }
    },
    "WriteTo": [
      {
        "Name": "File",
        "Args": {
          "path": "logs/logs-.txt",
          "rollingInterval": "Day",
          "formatter": "Serilog.Formatting.Compact.CompactJsonFormatter,Serilog.Formatting.Compact"
        }
      }
    ]
  }
```

This application uses [Serilog](https://serilog.net/) for structured logging. By default,
application logs are captured at the `Debug` level, while noisy framework logs from ASP.NET
Core and other Microsoft libraries are limited to `Warning` (or `Error` for hosting
diagnostics) to keep output focused on what matters. Logs are written to disk in the
`./Enigma5.App/logs/` folder, with a new file created each day (e.g. `logs-20260902.txt`)
and formatted as compact JSON — making them easy to parse with log aggregation tools like
Seq, Elasticsearch, or Datadog.

---

**Important Note**: The Azure setup was tested only for Azure Virtual Machines with Managed Identities.

### Peers

A node is connected to other nodes by adding them as peers on the dashboard
([http://localhost:8081/dashboard](http://localhost:8081/dashboard)), once the private key is
unlocked. A peer has a host (the base URL of its public endpoint, for example its onion service
URL) and an address; ask the operator of the other node for both. Only one of the two nodes needs
to add the other.

A stored peer cannot be edited. If a peer's address or host changes, **remove the old entry
first, then add the new one**. Two entries for the same host must not exist at the same time: only
one of them is used, and it may be the wrong one.

If a peer stays `Disconnected`, check that the key is unlocked, that the host is reachable
(through Tor for `.onion` hosts, see `Socks5Proxy`), and that the address is still the peer's
current one. Press `Retry` to connect again at once.

A node that connected to this one, without being in this node's own list, is shown as an
`incoming` peer.

Locking the key of a node closes the connections that node opened to its peers, and those peers
show it as `Disconnected` at once. Nodes that connected *to* it notice the lock at their next run
of the bridge, within five minutes (about ten for a key locked from outside the node, for example
with `aenigma-lock-key`), and then show it as `Disconnected` too. Unlock the key to
restore normal operation; nothing has to be done on the other nodes, which connect again by
themselves.

### License

[![License: GPL v3 or later](https://img.shields.io/badge/License-GPLv3%2B-blue.svg)](https://www.gnu.org/licenses/gpl-3.0)

This project is licensed under the GNU General Public License v3.0. See the [LICENSE](./LICENSE) file for details.

### Contact

You can report errors or suggest improvements at [contact@aenigma.ro](mailto:contact@aenigma.ro)

