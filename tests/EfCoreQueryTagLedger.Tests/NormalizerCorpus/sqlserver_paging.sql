SELECT TOP (10) [b].[Id], [b].[Name], [b].[Rating]
FROM [Blogs] AS [b]
WHERE [b].[Rating] > 3.5 AND [b].[Name] <> N'LEAK it''s ''quoted'''
ORDER BY [b].[Name]
