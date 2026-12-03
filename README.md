# LakerProxy

Self-hosted reverse proxy for .NET, built on [YARP](https://github.com/dotnet/yarp), with automatic
Let's Encrypt certificates and live configuration from MongoDB. Ships with a REST management API
and a Windows desktop manager.

Point a wildcard DNS record at one server, add websites in the manager, and LakerProxy takes care of
routing, TLS certificates and renewals without restarts or config files per site.

## Features

- **Live configuration** — websites live in MongoDB; the proxy watches the collection and rebuilds
  its YARP routes on every change. No restarts, no appsettings edits.
- **Automatic TLS** — Let's Encrypt certificates per hostname via `http-01` or `dns-01`
  (a built-in ACME DNS server answers the `_acme-challenge` records). Single-domain, wildcard and
  wildcard-with-apex scopes. Certificates are stored with the website and renewed automatically.
- **SNI with the full chain** — the certificate is chosen per TLS handshake from the hostname and
  served with the complete issued chain, not a locally rebuilt one.
- **Multiple website kinds** — reverse proxy (optionally keeping the original `Host` header),
  temporary and permanent redirects, static site hosting, info/health pages, ACL-filtered
  redirects, and offline/404 placeholders.
- **Static sites from a zip** — deploy a zip from CI (GitHub Actions, curl) to a per-site
  endpoint with a site-bound deploy key, or upload it from the manager; served from MongoDB with
  pre-compressed Brotli/gzip assets, default documents, SPA fallback and custom 404.
  See [Hosting a static site](#hosting-a-static-site).
- **HTTP/1.1, HTTP/2 and HTTP/3** on port 443, plain HTTP on port 80 with optional HTTPS redirect.
- **Per-website upload limits**, destination protocol selection, an option to accept any
  destination certificate (self-signed backends) and tags/filters for organising many sites.
- **Built-in protection** — IP blocklist feeds (DShield format or plain IP/CIDR lists) combined
  with a runtime block index fed by suspicious-request detection; allow-list for private ranges.
- **Management REST API** with bearer-token API users and per-user rights, Swagger UI in Debug
  builds.
- **Desktop manager** (WPF) — manage servers, websites, certificates, ACME accounts, API users and
  live logs from one window; multiple proxy servers can be managed from a single manager.
- **Runs as a systemd service** on Linux; the proxy itself is cross-platform (.NET 10).

## Repository layout

| Project | Purpose |
| --- | --- |
| `src/LakerProxy` | Core library: domain models, enums, settings. No ASP.NET dependencies. |
| `src/LakerProxy.Storage` | MongoDB persistence (collections, BSON class maps). |
| `src/LakerProxy.Runtime` | Bootstraps the application runtime and layered ini configuration. |
| `src/LakerProxy.WebApi` | REST API client and DTOs, shared by server and manager. |
| `src/LakerProxy.ProxyApp` | The proxy server executable (ASP.NET Core + YARP), also hosts the management API. |
| `src/LakerProxy.ProxyPlayground` | The WPF desktop manager (`LakerProxyManager.exe`, Windows only). |

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download) to build; `aspnetcore-runtime-10.0` on the
  target server for framework-dependent deployments.
- A MongoDB instance (any recent version; a replica set is not required).
- Ports 80 and 443 reachable from the internet for `http-01` certificates, or UDP/TCP 53 delegated
  to the proxy for `dns-01` via the built-in ACME DNS server.
- Windows for the desktop manager.

### Package feeds

LakerProxy depends on a few `Lakerfield.*` packages. `Lakerfield.Acme` is on nuget.org; the
`Lakerfield.Core`, `Lakerfield.Reactive`, `Lakerfield.Storage` and `Lakerfield.Runtime` packages are
currently served from the Azure DevOps feed listed in `nuget.config`. Read access to that feed
requires credentials, which are **not** part of this repository. Add them to your user-level
NuGet configuration instead of editing `nuget.config`:

```powershell
dotnet nuget update source LakerfieldFeed `
  --username <user> --password <token> --store-password-in-clear-text `
  --configfile "$env:APPDATA\NuGet\NuGet.Config"
```

(Run `dotnet nuget add source` with the feed URL from `nuget.config` first if the source does not
exist in that file yet.) Publishing these packages to nuget.org is on the roadmap.

## Build

```powershell
dotnet build lakerproxy.slnx                          # everything
dotnet build src/LakerProxy.ProxyApp                  # server only
dotnet run --project src/LakerProxy.ProxyApp          # run the server (binds 80/443)
dotnet run --project src/LakerProxy.ProxyPlayground   # run the manager (Windows)
```

Shared package versions are pinned in `Directory.Build.targets`.

## Install on Ubuntu

### Prepare the host

`deploy/setup-ubuntu.sh` prepares a fresh Ubuntu server (22.04 or newer) for the proxy. Every
question shows the current or suggested value; edit it inline or press enter. Download it and
run it from the file, so you can inspect it first and re-run a single section later:

```bash
curl -fsSLO https://raw.githubusercontent.com/lakerfield/lakerproxy/master/deploy/setup-ubuntu.sh
sudo bash setup-ubuntu.sh
```

- **system**: hostname (the proxy registers itself under it), timezone, base packages,
  unattended security updates, `libmsquic` from the Microsoft repository for HTTP/3, and the
  systemd-resolved stub listener on `127.0.0.53:53` is switched off so the built-in ACME DNS
  server can bind port 53.
- **firewall** (ufw): default deny incoming; `80/tcp`, `443/tcp`, `443/udp` (HTTP/3) and
  `53/udp` (ACME DNS, the server only listens on UDP) for IPv4 and IPv6; `22/tcp` only from the
  management addresses you enter. Without a management address no ssh rule is added and the
  script asks for confirmation.
- **network** (`/etc/netplan/00-installer-config.yaml`): static IPv4, static IPv6 on the WAN when
  you enter an IPv6 address and gateway (leave the address empty to disable IPv6). The first
  interface becomes `eth0` (WAN, `/24` when you type a bare IPv4 address and `/64` for a bare
  IPv6 address, gateway defaults to the
  first address of the range, Google DNS). The second becomes `eth1` (LAN, `/24`) with routes to
  the kubernetes clusters; each new route is prefilled with the previous one, so a second range
  to the same next hop is one edit away. Existing routes on the LAN interface are offered for
  reuse, other netplan files are moved aside and cloud-init's network config is disabled.
  Interfaces are matched by MAC address and renamed, which takes effect after a reboot.

Run one section with `--system`, `--firewall` or `--network`. Then install the proxy:

### Install the proxy

Server builds are published as [GitHub Releases](https://github.com/lakerfield/lakerproxy/releases)
(`lakerproxy-server-<version>-linux-x64.tar.gz`, self-contained, no .NET runtime needed on the
server). `deploy/install.sh` installs and updates from those releases on Ubuntu or Debian with
systemd.

```bash
curl -fsSL https://raw.githubusercontent.com/lakerfield/lakerproxy/master/deploy/install.sh | sudo bash
```

The first run creates the `lakerproxy` system user, asks for the settings the server needs
(MongoDB connection, hostname of the management API, admin token, Let's Encrypt account and
certificate subject), writes them to `/opt/lakerproxy/config/app-configuration.ini`, downloads
the latest release, verifies its SHA-256, installs the systemd unit and starts the service. The
admin token is generated for you unless you type your own; it is printed at the end together
with the API url for the manager. The questions read from the terminal, so the `curl | sudo bash`
form works.

The hostname, token and Let's Encrypt values are written to MongoDB at the very first start of
the server, which is why the script only enables and starts the service once they are complete.
After that first start they are managed in the manager and the ini values are ignored. To
correct the file before that first start, run the questions again or edit it by hand:

```bash
sudo lakerproxy-update --configure
sudo nano /opt/lakerproxy/config/app-configuration.ini
sudo systemctl enable --now lakerproxy
sudo systemctl start lakerproxy
sudo systemctl status lakerproxy
```

Without a terminal (cloud-init, automation) pass `--non-interactive`: the script then writes a
template configuration, installs the release and exits without starting the service.

Layout on the server:

```
/opt/lakerproxy/
  releases/<version>/             one directory per installed release
  current -> releases/<version>   switched atomically on update
  config/app-configuration.ini    your settings, survive updates
/etc/systemd/system/lakerproxy.service
/usr/local/bin/lakerproxy-update  copy of install.sh from the installed release
```

### Update, rollback, automation

```bash
sudo lakerproxy-update                   # update to the latest release
sudo lakerproxy-update --check           # exit 0 = up to date, 10 = update available
sudo lakerproxy-update --version 2.0.1   # install a specific release, also for rollback
sudo lakerproxy-update --configure       # ask the configuration questions again
```

An update downloads the release next to the current one, switches the `current` symlink,
restarts the service and waits until the server answers on port 80. If it does not come up, the
script switches back to the previous release and restarts it. The last three releases are kept.

For unattended updates add a cron job, for example nightly:

```
0 4 * * * /usr/local/bin/lakerproxy-update >> /var/log/lakerproxy-update.log 2>&1
```

### Logs

The server logs to the systemd journal:

```bash
sudo journalctl -u lakerproxy -f                      # follow live
sudo journalctl -u lakerproxy -n 200 --no-pager       # last 200 lines
sudo journalctl -u lakerproxy --since "1 hour ago"    # time window, also --since today
sudo journalctl -u lakerproxy -p warning              # warnings and errors only
```

A failed upstream request is one line, `proxy <host><path> -> <destination> failed: <error> <message>`.
Certificate activity is in the manager's Acme logs tab; the Logs tab shows the server's log
collection in MongoDB, including the audit log of API changes.

### DNS records

The proxy server needs two records in your DNS zone, plus one record per website. The examples
assume the server's machine name is `proxy1` and your zone is `example.com`.

| Record | Type | Value | Purpose |
| --- | --- | --- | --- |
| `proxy1.example.com` | A (and AAAA) | public IP of the server | the server's own hostname; websites point here |
| `acme.proxy1.example.com` | NS | `proxy1.example.com` | delegates the ACME challenge zone to the built-in DNS server |
| `_acme-challenge.<website>` | CNAME | `<website-prefix>.acme.proxy1.example.com` | per website, only for `dns-01` (wildcards) |

- **Server hostname.** On first start the server registers itself under its machine name
  (`Environment.MachineName`) with `initial-hostname` from the configuration as its `Hostname`,
  for example `proxy1.example.com`; both can be changed later in the manager's Servers tab. The
  manager's *Check DNS* compares every website's A/AAAA records with the resolved addresses of
  its servers, so this record must exist.
- **ACME challenge zone.** The server defaults its `AcmeChallengeZone` to `acme.<hostname>`. Create
  an NS record for that zone pointing at the server hostname. Because the server answers the
  delegated zone itself, UDP port 53 must be reachable from the internet and no other DNS server
  may run on the machine. The NS target must resolve via an A record, not a CNAME.
- **Websites with `http-01`** (single hostnames) need nothing more than their A/AAAA record to the
  proxy. Validation happens over port 80. The `DomainWithWww` scope puts `www.<hostname>` in
  the same certificate; requests on `www.<hostname>` get a permanent redirect to the same URL on
  `<hostname>` (straight to https when a certificate is active)
- **Websites with `dns-01`** (wildcard and wildcard-with-apex scopes) need one CNAME:
  `_acme-challenge.<hostname>` → `<prefix>.<AcmeChallengeZone>`, where the prefix is the hostname
  with dots replaced by dashes. For `*.shop.example.com` that is
  `_acme-challenge.shop.example.com CNAME shop-example-com.acme.proxy1.example.com`. The manager
  shows the exact name and value on the website's detail page with copy buttons once the website
  is saved. The CNAME is permanent; the server publishes a fresh TXT record behind it for every
  renewal.
- A quick check from any machine:

  ```bash
  dig +short A proxy1.example.com
  dig +short NS acme.proxy1.example.com
  dig +short TXT shop-example-com.acme.proxy1.example.com @proxy1.example.com
  ```

  The last query returns nothing until a challenge is active, but it must not time out.

Notes:

- The service runs as an unprivileged user with `CAP_NET_BIND_SERVICE` for ports 80, 443 and 53.
- HTTP/3 needs `libmsquic` from the Microsoft package repository and UDP port 443 open; without
  it the server serves HTTP/1.1 and HTTP/2 only. `setup-ubuntu.sh` takes care of both.
- The script honours `LAKERPROXY_ROOT`, `LAKERPROXY_SERVICE`, `LAKERPROXY_USER` and
  `LAKERPROXY_KEEP` environment variables for non-default locations.

## Install the desktop manager

The Windows manager is distributed with [Velopack](https://velopack.io) and keeps itself up to
date: on start it checks `https://download.lakerproxy.net/manager`, downloads a newer release in
the background and offers a restart. Install it with

```
https://download.lakerproxy.net/manager/LakerProxyManager-win-Setup.exe
```

The default build is framework-dependent: Setup.exe installs the .NET 10 desktop runtime when it
is missing, which keeps the download around 11 MB. Releases can optionally include a portable zip
(`LakerProxyManager-win-Portable.zip`) for machines where nothing may be installed; the portable
build does not self-update.

## Configuration

The server reads `src/LakerProxy/app-configuration.ini` (committed defaults) and layers
`app-configuration-override.ini` on top (git-ignored, put your secrets there). Both are copied
next to the executable on build.

```ini
environment=dev

[storage]
mode=ConnectionString
connectionstring=mongodb://localhost
database=lakerproxy

[data]
# used once, at the very first start with an empty database
# hostname of the management API, created as website of kind ProxyApi
initial-hostname=localhost
initial-hostname-with-certificate=false
# creates the first admin API user; log in with this token from the manager
initial-admin-token=

# Let's Encrypt account (staging and live) and certificate subject, all required
acme-mail=
acme-organization=
acme-organization-unit=Development
acme-locality=
acme-state=
acme-country=NL

[security]
blocklist-feeds=https://feeds.dshield.org/block.txt
blocklist-refresh-minutes=60
blocklist-allow-list=127.0.0.0/8 ::1 10.0.0.0/8 172.16.0.0/12 192.168.0.0/16
```

## Getting started

1. Start MongoDB and create `app-configuration-override.ini` (development) with your connection
   string, a long random `initial-admin-token` and the `acme-*` values. On an installed server
   `install.sh` asks for these on the first run.
2. Run the proxy server. On first start it registers itself as a `Server` document keyed by the
   machine name with `initial-hostname` as its hostname, creates a `ProxyApi` website on that
   hostname and the initial admin API user from the token.
3. Enable the `Proxy` and `LetsEncrypt` services on that server (via the manager or the API) and
   add a website of kind `ProxyApi` on the hostname where you want to reach the management API.
4. Start the manager, add the proxy server with its API URL and the admin token, and begin adding
   websites. Certificates are requested in the background once a website is saved with a
   certificate scope.

### Acl lists: named ip lists for website filters

A website filter (allow or block, optionally with a redirect) takes a list of ip addresses and
cidr ranges. When the same addresses apply to many websites, put them in an *acl list* (manager
tab "Acl lists", api `/api/v1/acllist`) and reference the list in the website's acl as `@name`,
mixed with plain addresses if needed. The proxy expands the lists in memory when it loads the
websites, so changing a list immediately applies to every website that references it, and the
per-connection check stays as cheap as before. A list cannot be deleted or renamed while a website
references it, and a website cannot be saved with an unknown `@name`. The api returns the expanded
addresses read-only in `FilterAclResolved`, the manager shows them in the acl tooltip. In both the
website acl and an acl list, text after `#` on a line is a comment (`203.0.113.4  # office
router`); it is stored with the line and ignored when the address is parsed.

### Export, import and backup of websites

*Export* in the manager writes one `<hostname>.website.json` per selected website: the
configuration, the active certificate with its private key and the uploaded static zip (the file
is a backup, keep it private). *Import* reads such files into the connected proxy server, so a
website can be moved between proxy servers with separate databases without a new certificate
request. Server names and the acme account code are imported as-is; names unknown on the
receiving server fall back to the defaults of a new website (the receiving server and its acme
account), and the import result lists every such mapping. The import asks for optional extra tags
that are added to every imported website, handy to find them back after a migration. An existing
hostname asks before it is overwritten. Renewal afterwards uses the acme account of the receiving
server; certificates are not tied to the account that issued them. When the zip of a static
website cannot be downloaded the export still writes the configuration and certificate and
reports the website as exported without zip.

## Hosting a static site

LakerProxy can serve a static site straight from a zip file, no web server or file share on the
proxy host needed. The zip is stored in MongoDB next to the website, so every proxy server in the
cluster serves the same content and a new upload goes live immediately.

### Prepare the zip

- Put the site files at the **root** of the archive: `index.html`, not `dist/index.html`. Paths
  inside the zip map one to one onto URLs.
- `index.html` is the default document for `/` and for every directory. A request for `/contact`
  falls back to `/contact/index.html` when no file named `contact` exists.
- Add a `200.html` for single-page apps: unknown routes are served from it with status 200
  (Surge convention). Without it, unknown routes return `404.html` with status 404 if present
  (GitHub Pages / Netlify convention), otherwise an empty 404.
- Text assets (`.html`, `.js`, `.css`, `.svg`, `.json`, `.webmanifest`) are pre-compressed to
  Brotli and gzip when the zip is loaded and served according to `Accept-Encoding`.
- Cache headers follow common conventions: HTML and `service-worker.js` are `no-store`, other
  `.js` files are cached for a year (use hashed file names), images and fonts for a week.
- The uncompressed size is limited per website via **Max website data size** (default 20 MB,
  hard limit 256 MB). The limit is checked against the real decompressed bytes, not the zip
  headers.

### Upload

1. Create the website with kind **StaticSite** and request a certificate as usual.
2. In the manager, create an API user with role **WebsiteDeploy** and bind it to that website.
   The resulting key can only upload content for this one site.
3. Deploy by posting the zip to the site's own hostname:

   ```bash
   curl -sS -X POST "https://www.example.com/.well-known/lakerproxy/upload-website" \
     -H "Authorization: Bearer <deploy-key>" \
     -F "file=@site.zip"
   ```

The endpoint only answers over HTTPS and only to a valid key bound to that website; everything
else falls through to the normal site, so it is invisible to scanners. Invalid keys count towards
the per-IP block threshold. Each upload replaces the previous content atomically, the old zip is
removed once nothing references it anymore, and uploads are written to the audit log.

For a one-off upload without a deploy key, select the website in the manager and use *Upload zip*;
*Delete zip* detaches the content again.

### Deploy from GitHub Actions

Store the deploy key as a repository secret (for example `LAKERPROXY_DEPLOY_KEY`) and add a step
after your build:

```yaml
- name: Package site
  run: cd dist && zip -r ../site.zip .

- name: Deploy to LakerProxy
  run: |
    curl -sS --fail-with-body -X POST "https://www.example.com/.well-known/lakerproxy/upload-website" \
      -H "Authorization: Bearer ${{ secrets.LAKERPROXY_DEPLOY_KEY }}" \
      -F "file=@site.zip"
```

Zip from inside the output directory so the files land at the root of the archive.

## How it works

1. **Startup** — the server loads or creates its own `Server` document from MongoDB. Its service
   flags decide which background services run: the YARP proxy, the Let's Encrypt renewer and the
   ACME DNS server.
2. **Reactive config** — the proxy subscribes to changes on the `Website` collection and rebuilds
   YARP's in-memory routes/clusters and the hostname → website index on every change.
3. **TLS** — Kestrel's TLS handshake callback resolves the hostname to a website and hands back
   that website's certificate and chain.
4. **Request pipeline** — malicious-IP filter → suspicious-request detection → website resolution
   by hostname → ACME `http-01` challenge handler → HTTPS redirect → per-website body-size limit →
   dispatch on `WebsiteKind` (proxy, redirect, static site, info, API, 404).
5. **Certificates** — issued and renewed by a background service; PFX/PEM material is stored in
   the website document.

## Releasing (maintainers)

Server releases are built by the **Release server** workflow (`.github/workflows/release.yaml`):
GitHub → Actions → Release server → *Run workflow*, enter the semver (for example `2.0.0`; a
`-beta.1` suffix marks a pre-release). The workflow validates the version, publishes the server
for linux-x64, packs it with `version.txt` and `install.sh`, writes a `.sha256` file, tags the
commit as `v<version>` and creates the GitHub Release with generated notes. Servers pick it up
with `lakerproxy-update`.

The workflow needs two repository secrets to restore the `Lakerfield.*` packages:
`LAKERFIELD_FEED_USER` and `LAKERFIELD_FEED_PAT` (a read-only Azure DevOps PAT).

### Manager releases

The **Release manager** workflow (`.github/workflows/release-manager.yaml`) publishes the manager
for win-x64, packs it with `vpk`, signs it and uploads the Velopack feed to the S3 bucket that is
served as `https://download.lakerproxy.net/manager/`. It downloads the previous releases first
so Velopack can produce delta packages, keeps the last ten releases, and finally creates a GitHub
Release tagged `manager-v<version>` with `LakerProxyManager-win-Setup.exe` (and the portable zip
when built) attached. Installed managers keep updating from the S3 feed; the GitHub Release is
for release notes and manual downloads. Server and manager versions may diverge; each workflow takes its own
version input. Two optional checkboxes: **self_contained** bundles the .NET runtime (about
140 MB instead of 11 MB) and **portable** adds the portable zip; both are off by default.

The signing certificate lives on a SafeNet USB token, so this workflow runs on a self-hosted
Windows runner (labels `self-hosted`, `windows`, `signing`) that is started in an interactive
session, not as a service, otherwise the PIN prompt never appears. One-time setup on that machine:

1. Install the GitHub Actions runner and register it with those labels; start it with `run.cmd`.
2. .NET 10 SDK, and the `LakerfieldFeed` credentials in the user-level NuGet config (see
   [Package feeds](#package-feeds)). The workflow installs `vpk` itself.
3. SafeNet Authentication Client with the token inserted; note the certificate thumbprint.

Repository variables: `S3_ENDPOINT` (the provider's S3 API endpoint, not the download domain),
`S3_BUCKET`, optional `S3_PREFIX` (empty = bucket root), optional `S3_REGION`, and
`SIGN_THUMBPRINT` (leave empty for an unsigned test build). Repository secrets: `S3_KEY_ID` and
`S3_SECRET`. When `download.lakerproxy.net` exposes the storage account with the bucket name as
first path segment, a bucket named `manager` with an empty prefix yields exactly the
`https://download.lakerproxy.net/manager/` feed URL that `AppUpdater.cs` expects.
Keep the `vpk` version in the workflow equal to the `Velopack` package version in
`LakerProxy.ProxyPlayground.csproj`.

`assets/download/index.html` is the landing page for `https://download.lakerproxy.net/`: upload it
together with `assets/download/favicon.ico` manually to the bucket root once (they are not part of
the workflow). The page links to the installer and reads the current version from
`manager/releases.win.json`. The favicon is a copy of the manager's `lakerproxy.ico`.

Because the repository is public, restrict who can run workflows on the self-hosted runner:
Settings → Actions → require approval for all outside collaborators, and keep this workflow on
`workflow_dispatch` only.

## Status

LakerProxy has been running production sites for several years but the public repository is new.
Expect rough edges in documentation and no test suite yet. Issues and pull requests are welcome.

## License

To be decided — see the repository's LICENSE file once added.
