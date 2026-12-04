# Web portal dev backend (PocketBase)

LAN-only dev stack for the homelab. Not for production: the production host is the Dokploy VPS (same container, different compose/Dokploy app).

## Set up

1. Create a small VM or LXC on Proxmox (Debian/Ubuntu, 2 vCPU, 2 GB RAM, 20 GB disk is plenty) and install Docker + the compose plugin.
2. Copy this folder to it, then:
   ```
   cp .env.example .env
   docker compose up -d --build
   ```
3. Open `http://<vm-ip>:8090/_/` and create the first admin account (done in the browser; nothing is stored in git).
4. Check `http://<vm-ip>:8090/api/health` returns OK.

## Notes

- `PB_VERSION` is pinned in the Dockerfile and `.env`; check the PocketBase release page before bumping. It has not been run from this repo yet: the first `docker compose up` is the real test.
- Data lives in `data/pb_data` (database and uploaded files). Back that folder up (Proxmox VM snapshot or backup job); restore means copying it back.
- Uploads go to local disk for now. Switching PocketBase to S3-compatible storage later is a setting in the admin UI and does not change the data model.
- Collections (plans, slots, media references) are not created yet. They get defined as migrations in `pb_migrations/` once the vertical slice (design doc, phase 3) fixes the fields.
- No remote access is set up. If contributors outside the LAN need to try it, put a Cloudflare Tunnel or Tailscale in front rather than opening router ports.
