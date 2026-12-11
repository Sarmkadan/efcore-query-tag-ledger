SELECT TOP (@__p_0) [b].[Id], [b].[Name], [b].[Rating]
FROM [Blogs] AS [b]
WHERE [b].[Rating] > 0.5 AND [b].[Name] <> N'O''Brien'
ORDER BY [b].[Name]
