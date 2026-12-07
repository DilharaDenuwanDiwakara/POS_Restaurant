/* Apply to every selectable application database. Role Id 1 keeps the application-level admin bypass. */
IF NOT EXISTS
(
    SELECT 1
    FROM [Auth].[Permission]
    WHERE [PermissionKey] = N'SETTINGS_SWITCH_PROFILE'
)
BEGIN
    INSERT INTO [Auth].[Permission] ([Module], [PermissionKey], [Description])
    VALUES (N'System', N'SETTINGS_SWITCH_PROFILE', N'Switch database profile after signing out');
END;
GO
