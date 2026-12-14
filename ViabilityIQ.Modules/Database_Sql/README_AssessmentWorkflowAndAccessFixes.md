# Assessment workflow and regional access fixes

Copy the included source files into their matching paths in the ViabilityIQ solution. Run `2026-12-13_ClientBusinessRegionalAccess.sql` against the ViabilityIQ database before deploying the matching application build. Apply the tenant role and region/site hierarchy migrations first.

The migration adds `CreatedBranchId` to clients and businesses and backfills it from each record creator's active tenant membership and default site. Records without a resolvable site remain unassigned; their creator and users with explicit record grants retain access. New records receive the active user's site automatically, and updates cannot change the owning site.

The migration runs the backfill and index creation through `sp_executesql` after conditionally adding the columns. This defers SQL Server compilation until the columns exist and avoids `Msg 207: Invalid column name 'CreatedBranchId'` on a first run. The script is safe to rerun if the columns were added by an earlier attempt; close or roll back any still-open transaction from a failed execution before retrying.

Access is enforced in repository reads, lookups, reference validation, and writes:

- Users can access their own records and records explicitly granted to them.
- Branch Managers can view all client/business records created at their assigned site. They can edit or delete another user's record only when explicitly granted; they retain normal access to records they own.
- Regional Managers can read client/business records from sites in their assigned region and manage records and assessments they create.
- Viewers have tenant-wide read-only access.
- Tenant Administrators and Owners retain tenant-wide operational access.
- Billing Managers remain limited to billing functions unless another role is also assigned.

The Regional Manager role is added for existing tenants by the migration and is available for assignment in tenant user management.

The assessment import now refreshes active assessment navigation indicators after successful or partial saves. Zero-only stock rows do not mark the Stock indicator as complete. Import preview offers an explicit, opt-in overwrite for matching existing records; duplicate rows within the uploaded file remain invalid. Cashflow Projections displays the assessment case number, and both application layouts constrain scrolling to their content surface to avoid a second page scrollbar.

After applying the source files and SQL migration, build with:

```powershell
dotnet build ViabilityIQ.Web\ViabilityIQ.Web.csproj --no-restore
```
