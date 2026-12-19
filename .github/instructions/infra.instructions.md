---
applyTo: "infra/**,.github/workflows/**,.github/actions/**,scripts/infra/**"
---

# Azure Infrastructure and Deployment Instructions

- Read the root `AGENTS.md` and `docs/TEAM.md`; consult the Azure Platform Specialist for platform or deployment changes.
- Treat Bicep and workflow files as security-sensitive. Keep OIDC/IAM permissions scoped, preserve production branch/environment guards, and never place secret values in source or logs.
- Use the repository's `dev` and `prod` parameter files and environment controls; do not infer a staging environment or a residency commitment.
- Check current Microsoft documentation for service capabilities, region availability, and quotas before recommending them. Clearly cite sources and mark subscription-specific limits unverified.
- Assess deployment order, destructive effects, migration compatibility, cost, health checks, and rollback. Do not execute cloud deployment commands without explicit user authorization.
- Prefer existing scripts and workflows; validate templates with established project tooling and report exactly which validation ran.
