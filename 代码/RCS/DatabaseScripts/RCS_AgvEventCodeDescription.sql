IF OBJECT_ID(N'dbo.RCS_AgvEventCodeDescription', N'U') IS NOT NULL
BEGIN
    DROP TABLE dbo.RCS_AgvEventCodeDescription;
END
GO

CREATE TABLE dbo.RCS_AgvEventCodeDescription
(
    EventCode INT NOT NULL CONSTRAINT PK_RCS_AgvEventCodeDescription PRIMARY KEY,
    Description NVARCHAR(500) NOT NULL
);
GO

INSERT INTO dbo.RCS_AgvEventCodeDescription (EventCode, Description)
VALUES
(31001, N'CVC600 controller failure'),
(31002, N'DCD steering drive failure'),
(31003, N'ACD or ACS traction drive failure'),
(31004, N'Extended IO module failure'),
(31005, N'LS2000 navigation scanner failure'),
(31006, N'Lifting system failure'),
(31007, N'Charging timeout'),
(31008, N'(M)Low Power, Please Charge.'),
(31016, N'(M)AGV lost position, reloaction it.'),
(31023, N'(M)Please release emergency stop button and reset button when safe.'),
(31024, N'(M)Please release stop button and reset button when safe.'),
(31025, N'(M)AGV out of safe area, relocation it.'),
(31026, N'(M)AGV is Local mode, can''t not work.'),
(31027, N'(M)Nothing to Pick up.'),
(31028, N'(M)Something in fork. Remove it ane push reset button.'),
(31030, N'(M)Loss of cargo'),
(31032, N'(M)Obstacle in front'),
(31033, N'(M)Obstacle behind'),
(31034, N'(M)Safety edge triggered'),
(31035, N'(M)Obstacle detected at fork tips'),
(31036, N'(M)There are obstacles at a height.'),
(31037, N'(M)Safety key must on OFF'),
(31038, N'(M)AGV has been in the traffic control area for a long time, it should be manually driven out of the traffic control zone.'),
(31040, N'(M)Manually remove the goods and then reinsert them into the system'),
(31041, N'(M)Oblique scanner detected obstacle');
GO
