-- SQL Server on a fictitious catalog: completion, hover and syntax checking, no execution.
-- Identifiers in [brackets], @name parameters, first rows through TOP, batches separated by GO.
-- Try Ctrl+Space after "c.", after FROM, or type @ for the @MaxRows parameter.

SELECT TOP (@MaxRows) c.Name, c.City, c.[Group]
FROM dbo.Customers c
WHERE c.City = 'Lyon'
ORDER BY c.Name;
GO

EXEC dbo.GetCustomerOrders @MaxRows;
GO

-- Badly laid out on purpose: Shift+Alt+F. The operators & and <> are kept, -1 stays a sign.
select c.Id,c.Name from dbo.Customers c left join dbo.Orders o on o.CustomerId=c.Id where c.Id&4<>0 and o.Id<>-1 and c.City in (select City from dbo.Customers where Name like N'A%')
GO
