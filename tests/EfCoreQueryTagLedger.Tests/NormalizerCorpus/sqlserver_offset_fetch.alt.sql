SELECT [b].[Id], [b].[Name]
FROM [Blogs] AS [b]
WHERE [b].[Name] LIKE N'%core%'
ORDER BY [b].[Name]
OFFSET @p0 ROWS FETCH NEXT @p1 ROWS ONLY
