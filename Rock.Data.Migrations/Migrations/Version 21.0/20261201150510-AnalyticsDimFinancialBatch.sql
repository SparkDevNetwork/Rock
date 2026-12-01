-- Recreates the AnalyticsDimFinancialBatch view with the Id, Guid, ForeignId, ForeignGuid and
-- ForeignKey columns of its base table, which the AnalyticsDimFinancialBatch entity
-- maps through Entity<T>. BatchId and every existing column are unchanged.

CREATE OR ALTER VIEW [dbo].[AnalyticsDimFinancialBatch]
AS
SELECT fb.Id [BatchId]
    ,fb.[Name]
    ,fb.[BatchStartDateTime]
    ,fb.[BatchEndDateTime]
    ,CASE fb.[Status]
        WHEN 0
            THEN 'Pending'
        WHEN 1
            THEN 'Open'
        WHEN 2
            THEN 'Closed'
        ELSE NULL
        END [Status]
    ,c.NAME [Campus]
    ,fb.[AccountingSystemCode]
    ,fb.[ControlAmount]
	,1 [Count]
	,fb.[Id]
	,fb.[Guid]
	,fb.[ForeignId]
	,fb.[ForeignGuid]
	,fb.[ForeignKey]
FROM FinancialBatch fb
LEFT JOIN Campus c ON fb.CampusId = c.Id
