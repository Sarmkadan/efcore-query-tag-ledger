/* LEAK_block */ SELECT [t].[Id] -- LEAK_line
FROM [dbo].[Tags] AS [t]
WHERE [t].[Label] = N'-- LEAK_literal /* x */' AND [t].[Id] <> @__p_0 -- LEAK_tail
