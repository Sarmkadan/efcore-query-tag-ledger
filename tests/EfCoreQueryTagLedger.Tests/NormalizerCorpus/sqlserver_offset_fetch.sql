SELECT [b].[Id], [b].[Name]
FROM [Blogs] AS [b]
WHERE [b].[Name] LIKE N'%LEAK%'
ORDER BY [b].[Name]
OFFSET @__p_0 ROWS FETCH NEXT @__p_1 ROWS ONLY
