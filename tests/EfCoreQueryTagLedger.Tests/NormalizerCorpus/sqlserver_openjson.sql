SELECT [b].[Id], [b].[Name]
FROM [Blogs] AS [b]
WHERE [b].[Id] IN (
    SELECT [j].[value]
    FROM OPENJSON(@ids) WITH ([value] int '$.LEAK') AS [j]
)
