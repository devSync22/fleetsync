# Azure VM hosting runbook

How FleetSync is hosted on Azure: what runs where, how teammates get access, and how to set up, deploy and troubleshoot the server.

Owner: Senuth Dintharu (Welihena) · Last updated: 2026-12-11

## Status

| Step | State |
| --- | --- |
| Azure for Students subscription, resource group, budget alert | Done |
| VM created, SSH locked down, firewall rules (NSG + ufw) | Done |
| SSH logins for teammates | In progress |
| Azure Database for PostgreSQL + firewall rules | Planned |
| Docker + Caddy on the VM | Planned |
| API Dockerfile, first deploy, production migrations | Planned |

## Architecture

| Piece | Where it runs | Cost |
| --- | --- | --- |
| API (ASP.NET Core 10 + SignalR) | Docker container on the VM, reachable only through Caddy | Free |
| HTTPS / reverse proxy | Caddy container on the VM (ports 80 and 443) | Free |
| Production database | Azure Database for PostgreSQL, Burstable B1ms, 32 GB | Free for 12 months |
| VM | `Standard_B2ats_v2` (2 vCPU, 1 GB RAM), Ubuntu 24.04, 64 GB premium SSD | Free (750 h/month) |
| Public IP | Standard SKU, DNS name below | A few USD/month |
| Development database | Supabase, unchanged (ADR-0003) | Free |
| Mobile app | Phones; only needs the public API URL | - |

Everything lives in the resource group `rg-fleetsync`, so costs and access are managed in one place.

### Names

| Thing | Value |
| --- | --- |
| Resource group | `rg-fleetsync` |
| Region | `eastasia` (Hong Kong) |
| VM / admin user | `fleetsync-vm` / `fleetsync` |
| Server address | `fleetsync-dsw.eastasia.cloudapp.azure.com` |
| NSG | `fleetsync-vmNSG` |
| PostgreSQL server / database | `fleetsync-pg-dsw` / `fleetsync` |
| App folder on the VM | `/home/fleetsync/fleetsync` |

### Why East Asia and B2ats v2

The Azure for Students subscription only allows `koreacentral`, `eastasia`, `indonesiacentral`, `uaenorth` and `southafricanorth`. `B1s` is blocked in all of them for this subscription. `Standard_B2ats_v2` is available in `eastasia` and is on the subscription's free services list (750 hours/month), and `Standard_B1ms` PostgreSQL is available there too, so the VM and database share a region.

Check the allowed regions and a size's availability with:

```bash
az policy assignment list --query "[].parameters" -o json
az vm list-skus --location eastasia --size Standard_B2ats_v2 --all -o table
```

### Cost control

- Budget `Azure-for-free-students`: USD 100, annual, alerts at 50% and 80% actual and 100% forecast.
- The VM runs 24/7: 750 free hours/month covers a full month, and the public IP is billed even when the VM is stopped.
- Free outbound data is 15 GB/month. Compress proof-of-delivery photos in the app before upload.

## Rules

| Rule | Why |
| --- | --- |
| Only ports 22, 80 and 443 are open (NSG and ufw) | The API port and the database are never public |
| SSH keys only: no passwords, no root login, fail2ban on | Stops password guessing |
| One login per person; never share a private key | We know who did what and can remove one person |
| Secrets live only in the VM's `.env` (chmod 600), never in Git | Database password and JWT key stay private |
| Production migrations only from `main`, by Thamod, Senuth or Prasad (ADR-0003) | One clean schema history |
| Only Caddy publishes Docker ports; the API publishes none | Docker bypasses ufw |
| Ask before installing packages, changing firewall rules, or restarting the VM/containers | The apps and payments depend on it |

## Access

There are two kinds of access:

| | SSH login | Azure portal / CLI |
| --- | --- | --- |
| Gives | A terminal inside the VM | Managing Azure resources (VM, database, costs) |
| Who | Anyone who deploys or reads logs | Only people who create or change resources |

The subscription owner is Senuth. The team leader gets **Contributor** on `rg-fleetsync` (portal: rg-fleetsync → Access control (IAM) → Add role assignment → Contributor). Everyone else only needs SSH.

### Getting an SSH login (teammates)

A key pair is a padlock (`fleetsync_azure.pub`, safe to share) and its key (`fleetsync_azure`, never leaves your laptop). Send Senuth **only** the `.pub` file and the username you want (lowercase, no spaces).

**Windows (PowerShell)**

```powershell
ssh -V   # if "not recognized": Settings > System > Optional features > OpenSSH Client
mkdir $HOME\.ssh -Force
ssh-keygen -t ed25519 -C "yourname-fleetsync" -f "$HOME\.ssh\fleetsync_azure"
explorer $HOME\.ssh   # send only fleetsync_azure.pub
```

After you are added, create the shortcut file:

```powershell
New-Item -ItemType File -Force "$HOME\.ssh\config"
notepad "$HOME\.ssh\config"
```

**Linux / macOS**

```bash
ssh-keygen -t ed25519 -C "yourname-fleetsync" -f ~/.ssh/fleetsync_azure
nano ~/.ssh/config
chmod 600 ~/.ssh/config
```

**The config block (all systems)** - change `User` to your own username:

```text
Host fleetsync
    HostName fleetsync-dsw.eastasia.cloudapp.azure.com
    User yourname
    IdentityFile ~/.ssh/fleetsync_azure
    IdentitiesOnly yes
```

Then log in with `ssh fleetsync`. The prompt shows `yourname@fleetsync-vm:~$`.

Optional: VS Code's **Remote - SSH** extension can open the server using the same config (`Ctrl+Shift+P` → Remote-SSH: Connect to Host → `fleetsync`).

### Adding or removing a login (admin)

```bash
az vm user update --resource-group rg-fleetsync --name fleetsync-vm \
  --username <name> --ssh-key-value "$(cat <name>.pub)"

az vm user delete --resource-group rg-fleetsync --name fleetsync-vm --username <name>
```

## Setup (admin)

Run `az` commands on your laptop. Commands marked **On the VM** run in the SSH session.

### 1. Azure basics

```bash
az login
az account show --output table          # must show "Azure for Students"
az group create --name rg-fleetsync --location eastasia
```

### 2. VM

```bash
ssh-keygen -t ed25519 -C "admin-fleetsync" -f ~/.ssh/fleetsync_azure

az vm create \
  --resource-group rg-fleetsync \
  --location eastasia \
  --name fleetsync-vm \
  --image Ubuntu2404 \
  --size Standard_B2ats_v2 \
  --admin-username fleetsync \
  --ssh-key-values ~/.ssh/fleetsync_azure.pub \
  --public-ip-sku Standard \
  --public-ip-address-dns-name fleetsync-dsw \
  --storage-sku Premium_LRS \
  --os-disk-size-gb 64
```

**On the VM** - updates, SSH lock-down, fail2ban, swap:

```bash
sudo apt update && sudo apt upgrade -y
sudo tee /etc/ssh/sshd_config.d/99-fleetsync.conf > /dev/null <<'EOF'
PermitRootLogin no
PasswordAuthentication no
KbdInteractiveAuthentication no
MaxAuthTries 3
EOF
sudo sshd -t && sudo systemctl reload ssh
sudo apt install -y fail2ban unattended-upgrades

sudo fallocate -l 2G /swapfile
sudo chmod 600 /swapfile
sudo mkswap /swapfile && sudo swapon /swapfile
echo '/swapfile none swap sw 0 0' | sudo tee -a /etc/fstab
```

Test a second SSH login before closing the first session.

### 3. Traffic rules

```bash
az vm open-port --resource-group rg-fleetsync --name fleetsync-vm --port 80,443 --priority 1010
az network nsg rule list --resource-group rg-fleetsync --nsg-name fleetsync-vmNSG --output table
```

**On the VM** (allow OpenSSH before enabling):

```bash
sudo ufw default deny incoming
sudo ufw default allow outgoing
sudo ufw allow OpenSSH
sudo ufw allow 80,443/tcp
sudo ufw enable
sudo ufw status verbose
```

### 4. PostgreSQL

```bash
az postgres flexible-server create \
  --resource-group rg-fleetsync --name fleetsync-pg-dsw --location eastasia \
  --tier Burstable --sku-name Standard_B1ms --storage-size 32 --version 16 \
  --admin-user fleetadmin --admin-password '<strong-password>' \
  --public-access None

az postgres flexible-server db create --resource-group rg-fleetsync \
  --server-name fleetsync-pg-dsw --database-name fleetsync

VMIP=$(az vm show -d -g rg-fleetsync -n fleetsync-vm --query publicIps -o tsv)
az postgres flexible-server firewall-rule create -g rg-fleetsync --name fleetsync-pg-dsw \
  --rule-name fleetsync-vm --start-ip-address $VMIP --end-ip-address $VMIP
```

Add one firewall rule per admin laptop that runs migrations. Never add `0.0.0.0` (it allows every Azure customer's services). The password lives in a password manager and the VM's `.env` only.

Connection string (Npgsql), stored as `ConnectionStrings__FleetSyncDatabase`:

```text
Host=fleetsync-pg-dsw.postgres.database.azure.com;Database=fleetsync;Username=fleetadmin;Password=<password>;SSL Mode=Require
```

### 5. Docker and Caddy

**On the VM:**

```bash
curl -fsSL https://get.docker.com | sudo sh
sudo usermod -aG docker $USER
sudo tee /etc/docker/daemon.json > /dev/null <<'EOF'
{ "log-driver": "json-file", "log-opts": { "max-size": "10m", "max-file": "3" } }
EOF
sudo systemctl restart docker
# log out and back in so the docker group applies
mkdir -p ~/fleetsync && cd ~/fleetsync
```

`~/fleetsync/.env` (chmod 600; real key names come from the API's configuration):

```text
ASPNETCORE_ENVIRONMENT=Production
ConnectionStrings__FleetSyncDatabase=<connection string>
Jwt__Key=<openssl rand -base64 64>
Cors__AllowedOrigins__0=https://<web app address>
```

`~/fleetsync/compose.yaml`:

```yaml
services:
  api:
    image: fleetsync-api:latest
    restart: unless-stopped
    env_file: .env
    expose:
      - "8080"   # reachable by Caddy only, not published

  caddy:
    image: caddy:2
    restart: unless-stopped
    ports:
      - "80:80"
      - "443:443"
    volumes:
      - ./Caddyfile:/etc/caddy/Caddyfile:ro
      - caddy_data:/data
      - caddy_config:/config

volumes:
  caddy_data:
  caddy_config:
```

`~/fleetsync/Caddyfile`:

```text
{
    email <admin-email>
}

fleetsync-dsw.eastasia.cloudapp.azure.com {
    encode zstd gzip
    request_body {
        max_size 10MB
    }
    header {
        Strict-Transport-Security "max-age=31536000"
        X-Content-Type-Options "nosniff"
        X-Frame-Options "DENY"
        Referrer-Policy "strict-origin-when-cross-origin"
        -Server
    }
    reverse_proxy api:8080
}
```

Caddy obtains and renews the HTTPS certificate, redirects HTTP to HTTPS, and passes SignalR WebSockets through.

## Deploying

The image is built on a laptop from an up-to-date `main` and streamed to the VM over SSH; the 1 GB VM is too small to build .NET.

```bash
docker build -t fleetsync-api:latest -f <path to API Dockerfile> .
docker save fleetsync-api:latest | gzip | ssh fleetsync 'gunzip | docker load'
ssh fleetsync 'cd ~/fleetsync && docker compose up -d && docker image prune -f'
```

If the merge added migrations, apply them **before** starting the new image, from `main`, by Thamod, Senuth or Prasad:

```bash
export ConnectionStrings__FleetSyncDatabase='<production connection string>'
dotnet ef database update --project <module project> --startup-project <host project> --context <Context>   # once per module DbContext
unset ConnectionStrings__FleetSyncDatabase
```

Check: `curl https://fleetsync-dsw.eastasia.cloudapp.azure.com/health` returns 200.

| Client | URL |
| --- | --- |
| API base URL (web + mobile) | `https://fleetsync-dsw.eastasia.cloudapp.azure.com` |
| SignalR chat hub | `https://fleetsync-dsw.eastasia.cloudapp.azure.com/api/chat/hub` |

## Useful commands (on the VM)

| Task | Command |
| --- | --- |
| Containers | `docker compose ps` |
| Live API logs | `docker compose logs -f api` |
| Restart the API | `docker compose restart api` |
| Memory / swap | `free -h` |
| Disk | `df -h /` |
| Banned IPs | `sudo fail2ban-client status sshd` |
| Firewall | `sudo ufw status verbose` |

## Troubleshooting

| Symptom | Likely cause | Fix |
| --- | --- | --- |
| `RequestDisallowedByAzure` on create | Region not allowed for the subscription | Use one of the allowed regions (see "Why East Asia") |
| `NotAvailableForSubscription` | VM size blocked in that region | `az vm list-skus --location <region> --size <size> --all -o table` |
| `Permission denied (publickey)` | Wrong `User` in config, or login not created | Check the config block; ask the admin |
| `Could not resolve hostname fleetsync` | Config file missing or saved as `config.txt` | Rename it to `config` |
| `UNPROTECTED PRIVATE KEY FILE` | Key permissions too open | Windows: `icacls "$HOME\.ssh\fleetsync_azure" /inheritance:r /grant:r "$($env:USERNAME):F"`; Linux/macOS: `chmod 600 ~/.ssh/fleetsync_azure` |
| SSH times out | VM stopped, or network blocks port 22 | `az vm start -g rg-fleetsync -n fleetsync-vm`; try mobile data |
| Certificate error on HTTPS | Ports 80/443 closed or wrong name in Caddyfile | Check NSG/ufw and the Caddyfile; `docker compose logs caddy` |
| 502 Bad Gateway | API container crashed | `docker compose logs api`; usually a missing `.env` key |
| API can't reach the database | VM IP not in the database firewall | Re-add the VM firewall rule |
| `exit code 137` | Out of memory | Check swap with `free -h`; restart the API |
