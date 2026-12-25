# Deploying to a private-subnet Linux instance (no S3 release bucket)

Push to `main` -> GitHub Actions builds, tests, publishes (self-contained Linux) -> copies the archive **straight to the instance**
with `scp`, over SSH tunnelled through **SSM Session Manager** (the runner never needs network access to the subnet) ->
`remote-deploy.sh` switches the `current` symlink, restarts `expences-api` and checks `/health`; a failed check rolls back.

## Details you must provide

| Where | Name | Value |
|---|---|---|
| GitHub variable | `AWS_DEPLOY_ROLE_ARN` | IAM role GitHub assumes (OIDC) |
| GitHub variable | `AWS_REGION` | e.g. `ap-south-1` |
| GitHub variable | `INSTANCE_ID` | `i-0123456789abcdef0` |
| GitHub variable | `SSH_USER` | `ec2-user` (Amazon Linux) / `ubuntu` |
| GitHub **secret** | `SSH_PRIVATE_KEY` | private half of a deploy key (whole file, including BEGIN/END lines) |
| GitHub variables (optional) | `ALLOWED_HOSTS`, `SMTP_HOST`, `SMTP_PORT`, `SMTP_FROM`, `SMTP_FROM_NAME`, `SMTP_USERNAME` | written to `/etc/expences/api.env` on each deploy; blank ones are left as they are on the server |
| GitHub **secret** (optional) | `SMTP_PASSWORD` | the SMTP password (Gmail: an app password) |
| GitHub **secret** | `CONNECTION_STRING` | SQL Server connection string; each deploy writes it to `/etc/expences/api.env` as `ConnectionStrings__Default` |
| GitHub variable (optional) | `RUNTIME` | `linux-arm64` for Graviton; default `linux-x64` |

## One-time setup

1. **Deploy key**: `ssh-keygen -t ed25519 -f deploy_key -N ""`. Put `deploy_key` in the `SSH_PRIVATE_KEY` secret and append `deploy_key.pub`
   to `~/.ssh/authorized_keys` of `SSH_USER` on the instance (use Session Manager to get a shell). The user needs passwordless `sudo` (default on both distros).
2. **Instance**: SSM Agent running (preinstalled on Amazon Linux / Ubuntu AMIs), `sshd` running (it can listen on the private IP only; no inbound security group rule is needed),
   instance role `AmazonSSMManagedInstanceCore`. Private subnet reaches SSM through a NAT gateway, or VPC endpoints `ssm`, `ssmmessages`, `ec2messages`.
3. **GitHub OIDC role** (IAM > Identity providers > `token.actions.githubusercontent.com`, audience `sts.amazonaws.com`).
   Trust condition: `"token.actions.githubusercontent.com:sub": "repo:<owner>/<repo>:environment:production"`.
   Permissions: `ssm:StartSession` on `arn:aws:ec2:<region>:<account>:instance/<INSTANCE_ID>` and on
   `arn:aws:ssm:*:*:document/AWS-StartSSHSession`; `ssm:TerminateSession` and `ssm:ResumeSession` on `arn:aws:ssm:*:*:session/${aws:userid}-*`.
4. **Secrets file on the instance**, created once (never in GitHub):
   ```bash
   sudo mkdir -p /etc/expences && sudo tee /etc/expences/api.env >/dev/null <<'ENV'
   Jwt__Key=<32+ random characters>
   AllowedHosts=api.example.com
   Smtp__Host=smtp.gmail.com
   Smtp__From=you@gmail.com
   Smtp__Username=you@gmail.com
   Smtp__Password=<app password>
   S3__BucketName=<image bucket>
   ConnectionStrings__Default=Server=<host>,1433;Database=<db>;User Id=<user>;Password=<pw>;Encrypt=True;TrustServerCertificate=True
   S3__Region=ap-south-1
   ENV
   sudo chmod 600 /etc/expences/api.env
   ```
   `AllowedHosts` must list your real host names (the default only allows localhost). Image uploads still use S3: give the **instance role**
   `s3:PutObject/GetObject/DeleteObject` on `arn:aws:s3:::<image-bucket>/uploads/*`.
5. **GitHub** > Settings > Environments > `production` (optionally required reviewers), and add the variables/secret above.

## Notes

- App listens on `http://0.0.0.0:8080`, the port the web tier's nginx proxies `/api/` to (`10.0.2.10:8080`). The deploy removes the placeholder Docker container named `api` that was provisioned on that port. Set `AllowedHosts` in `/etc/expences/api.env` to the host name users type, because nginx forwards the original `Host` header.
- The database is SQL Server. Set `ConnectionStrings__Default` in `/etc/expences/api.env` (see step 4). Migrations run on startup (`Database:MigrateOnStartup`). Logs live in `/var/lib/expences` and survive deployments. A deploy has a few seconds of downtime.
- Releases: `/opt/expences/releases/<sha>` (5 kept), `current` symlink. Logs: `journalctl -u expences-api`.
- Manual rollback: `sudo ln -sfn /opt/expences/releases/<old> /opt/expences/current && sudo systemctl restart expences-api`.
