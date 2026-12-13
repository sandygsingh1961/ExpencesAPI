# Deploying to a private-subnet Linux instance

Push to `main` -> GitHub Actions builds, tests, publishes (self-contained Linux) -> uploads the archive to S3 ->
**SSM Run Command** tells the instance to download it, switch the `current` symlink, restart the service and check `/health`.
If the health check fails the instance returns to the previous release and the job fails.
No SSH, no inbound ports, no bastion: GitHub never connects to the instance.

## One-time AWS setup

1. **Instance** (Amazon Linux 2023 / Ubuntu, SSM Agent installed) in a private subnet, tagged `Role=spences-api`.
   Network: a NAT gateway, **or** VPC endpoints `ssm`, `ssmmessages`, `ec2messages` + an S3 gateway endpoint
   (SSM parameters need the `ssm` endpoint too).
2. **Instance role** = `AmazonSSMManagedInstanceCore` plus:
   - `s3:GetObject` on `arn:aws:s3:::<DEPLOY_BUCKET>/releases/*`
   - `ssm:GetParametersByPath` on `arn:aws:ssm:<region>:<account>:parameter/spences/prod*` and `kms:Decrypt` on the key of SecureString parameters
   - the S3 image permissions the app needs: `s3:PutObject/GetObject/DeleteObject` on `arn:aws:s3:::<IMAGE_BUCKET>/uploads/*`
3. **Deploy bucket**: a private S3 bucket (block public access) for release archives; add a lifecycle rule to expire `releases/` after 30 days.
4. **App settings** in Parameter Store under `/spences/prod/` (SecureString for secrets). The last path segment is the variable name:
   `Jwt__Key` (32+ chars), `Smtp__Host`, `Smtp__From`, `Smtp__Username`, `Smtp__Password`, `S3__BucketName`, `S3__Region`,
   `AllowedHosts` (your real host names, e.g. `api.example.com;*.elb.amazonaws.com`; the default list only allows localhost).
5. **GitHub OIDC role** (IAM > Identity providers > `token.actions.githubusercontent.com`, audience `sts.amazonaws.com`).
   Trust policy condition: `"token.actions.githubusercontent.com:sub": "repo:<owner>/<repo>:environment:production"`.
   Permissions: `s3:PutObject` on `<DEPLOY_BUCKET>/releases/*`; `ssm:SendCommand` on the `AWS-RunShellScript` document and on instances
   (condition `ssm:resourceTag/Role = spences-api`); `ssm:ListCommandInvocations`, `ssm:GetCommandInvocation`, `ssm:ListCommands`.
6. **GitHub** > Settings > Environments > `production` (add required reviewers if you want approvals), then repository/environment **variables**:

   | Variable | Example |
   |---|---|
   | `AWS_DEPLOY_ROLE_ARN` | `arn:aws:iam::123456789012:role/github-spences-deploy` |
   | `AWS_REGION` | `ap-south-1` |
   | `DEPLOY_BUCKET` | `spences-deploy-artifacts` |
   | `INSTANCE_TAG_VALUE` | `spences-api` |
   | `PARAM_PATH` | `/spences/prod` |
   | `RUNTIME` (optional) | `linux-arm64` for Graviton, default `linux-x64` |

## What runs where

- App listens on `http://0.0.0.0:5100`. Put an ALB (or NGINX) in front; target group health check `GET /health` on port 5100,
  success codes `200-399` (the app answers plain-HTTP requests with a redirect unless `X-Forwarded-Proto: https` is present).
  Instance security group: allow 5100 **only** from the ALB's security group.
- `ForwardedHeaders__TrustAll=true` is set on the instance so the ALB's `X-Forwarded-*` headers are trusted. Keep the security group rule above.
- SQLite (`Data/app.db`) and logs live in `/var/lib/spences` and survive deployments. SQLite means **one instance only**;
  for more, move to a shared database first. With one instance a deploy has a few seconds of downtime during restart.
- Releases: `/opt/spences/releases/<sha>` (5 kept), `current` symlink, service `spences-api`.
  Logs: `journalctl -u spences-api` (via Session Manager) or `/var/lib/spences/logs`.
- Manual rollback: re-run the workflow on an older commit, or `ln -sfn /opt/spences/releases/<old> /opt/spences/current && systemctl restart spences-api`.
