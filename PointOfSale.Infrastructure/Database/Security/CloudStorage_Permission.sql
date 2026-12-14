/* Apply to every selectable application database. Role Id 1 keeps the application-level admin bypass. */
IF NOT EXISTS
(
    SELECT 1
    FROM [Auth].[Permission]
    WHERE [PermissionKey] = N'SETTINGS_CONFIG_CLOUD_STORAGE'
)
BEGIN
    INSERT INTO [Auth].[Permission] ([Module], [PermissionKey], [Description])
    VALUES (N'System', N'SETTINGS_CONFIG_CLOUD_STORAGE', N'Configure Cloudflare R2 cloud storage credentials');
END;
GO
