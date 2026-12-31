-- OrderFlow API - one-time database bootstrap (Azure SQL, Entra ID only).
--
-- The App Service talks to Azure SQL with its system-assigned managed identity
-- (connection string: Authentication=Active Directory Managed Identity).
-- Azure SQL does not grant database permissions to a new identity automatically:
-- run this script once per environment, connected as the Entra ID administrator
-- (Azure Data Studio, or: sqlcmd -S <server>.database.windows.net -d sqldb-orderflow -G -U <admin-upn>).
--
-- Replace app-orderflow-dev and app-orderflow-dev/staging with the real App Service
-- name and its staging slot (the Entra ID display name of a slot is "<site>/<slot>").
--
-- db_ddladmin is required only while EF Core creates or migrates the schema at startup.
-- After the first successful start, remove it (least privilege):
--   ALTER ROLE db_ddladmin DROP MEMBER [app-orderflow-dev];
--   ALTER ROLE db_ddladmin DROP MEMBER [app-orderflow-dev/staging];
-- Subsequent schema changes are applied with migrations run by an administrator principal.

-- Production site identity
CREATE USER [app-orderflow-dev] FROM EXTERNAL PROVIDER;
ALTER ROLE db_datareader ADD MEMBER [app-orderflow-dev];
ALTER ROLE db_datawriter ADD MEMBER [app-orderflow-dev];
ALTER ROLE db_ddladmin ADD MEMBER [app-orderflow-dev];

-- Staging deployment slot identity (used by cd.yml before the slot swap)
CREATE USER [app-orderflow-dev/staging] FROM EXTERNAL PROVIDER;
ALTER ROLE db_datareader ADD MEMBER [app-orderflow-dev/staging];
ALTER ROLE db_datawriter ADD MEMBER [app-orderflow-dev/staging];
ALTER ROLE db_ddladmin ADD MEMBER [app-orderflow-dev/staging];

-- Verification: both principals must appear with the roles above.
SELECT dp.name AS principal_name, r.name AS role_name
FROM sys.database_role_members rm
JOIN sys.database_principals r ON rm.role_principal_id = r.principal_id
JOIN sys.database_principals dp ON rm.member_principal_id = dp.principal_id
WHERE dp.name IN ('app-orderflow-dev', 'app-orderflow-dev/staging')
ORDER BY dp.name, r.name;
