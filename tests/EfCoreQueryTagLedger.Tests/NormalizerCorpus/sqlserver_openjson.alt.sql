SELECT [b].[Id], [b].[Name]
FROM [Blogs] AS [b]
WHERE [b].[Id] IN (
    SELECT [j].[value]
    FROM OPENJSON(@__ids_0) WITH ([value] int '$.id') AS [j]
)
