---
author: Daniel Hazelbaker
date_created: 2026-10-22
summary: >-
  Inventory of every REVIEW_ preprocessor block on develop: .NET code that
  compiles but has not been signed off, stubs, and .NET Framework code that has
  no .NET side yet. Built so reviewers can work through it in batches.
  Companion to gap-audit.md.
contributors: []
---

# .NET Core REVIEW Inventory

## Summary

`Directory.Build.targets` defines `REVIEW_NETFRAMEWORK` with `NETFRAMEWORK`, and `REVIEW_NET` with `NET`. The `REVIEW_` prefix marks code that still needs a look during the .NET Core conversion. This file lists those blocks so each one can be reviewed and then either signed off (change the symbol to `NETFRAMEWORK` or `NET`, or remove the `#if`) or recorded in the [gap audit](gap-audit.md).

The tables come from a script, in the [appendix](#appendix-generator-script). It reads a commit, not your working tree. Do not edit the tables by hand. Fix the code, then run the script again.

How to read it:

- **Location** is the whole `#if` to `#endif` span, with line numbers from the commit named under Counts.
- **Near member** is a guess at the enclosing method, or the first member declared in the block. It is sometimes wrong.
- **.NET lines** and **.NET Framework lines** leave out blank lines and comment lines.
- A nested block is counted on its own, and its lines also count toward the block around it.
- A block can be listed as converted and still be incomplete. The script only finds stubs that throw, are empty, or return a default value.

## Suggested review approach

1. Start with the stubs. Fix each one, or confirm that the gap audit covers it.
2. Then review the converted blocks by area. Most follow a few patterns, so learn a pattern once and move quickly:
   - `DbGeography` to NetTopologySuite. In-memory `Distance()` and `Buffer()` work in planar degrees, not meters.
   - `DbFunctions` and `SqlFunctions` to `EF.Functions` or CLR date math. Watch for client-side evaluation, and for truncating instead of rounding.
   - EF6 `DbEntityEntry`, `ObjectContext` and `Configuration.*` to the EF Core `ChangeTracker`.
   - `HttpContext.Current` to `RockRequestContextAccessor.Current`. Watch for code that runs outside a request.
   - Quartz 2 to the Quartz 3 async API.
3. For blocks with no .NET side, decide whether .NET needs the code. If it is WebForms only, change the symbol to `NETFRAMEWORK`. If not, it is a gap.
4. Skip features on the [feature retirement schedule](https://community.rockrms.com/feature-retirement). The gap audit's "Retiring features" section lists them.
5. Where possible, run the code on .NET. The integration tests run on both frameworks. Query translation and client evaluation problems only show at runtime.

<!-- generated:start -->

## Counts

Generated from `origin/develop` (0966d0e76c, committed 2026-12-28). **1188** `REVIEW_` blocks in **559** files.

| Kind | Blocks | Files | What it means |
|---|---|---|---|
| Stub | 70 | 44 | The .NET side is empty, throws, or only returns a default value. |
| Converted | 509 | 231 | The .NET side has code that nobody has signed off. |
| No .NET side | 501 | 342 | The code only exists on .NET Framework. |
| `using` only | 101 | 90 | Only swaps `using` directives. Not listed below. |
| Attribute only | 5 | 5 | Only .NET Framework attributes. Not listed below. |
| Not built for .NET | 2 | 2 | The project files leave the whole file out of the .NET build. Not listed below. |

## Summary by area

| Area | Stubs | Converted | No .NET side |
|---|---|---|---|
| `Rock.AI.Agent.Tests/Skills/GroupSkill` |  | 2 | 2 |
| `Rock.AI.Agent.Tests/Skills/NoteSkill` |  |  | 2 |
| `Rock.Blocks/Administration` |  |  | 4 |
| `Rock.Blocks/CheckIn` |  |  | 1 |
| `Rock.Blocks/CheckIn/Manager` |  |  | 2 |
| `Rock.Blocks/Cms` | 1 | 4 | 3 |
| `Rock.Blocks/Communication` |  | 1 |  |
| `Rock.Blocks/Connection` |  | 8 |  |
| `Rock.Blocks/Core` | 6 | 1 |  |
| `Rock.Blocks/Engagement` |  | 4 |  |
| `Rock.Blocks/Engagement/SignUp` |  | 4 |  |
| `Rock.Blocks/Engagement/Steps` |  | 1 |  |
| `Rock.Blocks/Event` | 1 |  |  |
| `Rock.Blocks/Finance` | 3 | 3 | 2 |
| `Rock.Blocks/Finance/Public` |  | 1 |  |
| `Rock.Blocks/Group` |  | 9 | 2 |
| `Rock.Blocks/Mobile` |  |  | 2 |
| `Rock.Blocks/Mobile/Cms` |  | 2 |  |
| `Rock.Blocks/Mobile/Connection` |  |  | 6 |
| `Rock.Blocks/Reporting` |  | 1 | 3 |
| `Rock.Blocks/Rsvp` |  |  | 1 |
| `Rock.Blocks/Security` | 2 |  | 1 |
| `Rock.Blocks/Utility` |  | 1 |  |
| `Rock.Blocks/Workflow` | 1 | 1 | 2 |
| `Rock.NCOA` |  | 3 |  |
| `Rock.Rest` |  | 22 | 3 |
| `Rock.Rest/Filters` |  | 19 | 3 |
| `Rock.Rest/v2` | 3 | 68 | 12 |
| `Rock.Rest/v2/Models` |  | 1 |  |
| `Rock.Slingshot/BulkImport` |  |  | 6 |
| `Rock.Slingshot/SlingshotImport` |  | 2 | 1 |
| `Rock.Tests.Integration/Core` |  |  | 2 |
| `Rock.Tests.Integration/Core/Field` |  |  | 2 |
| `Rock.Tests.Integration/Core/Lava` |  | 1 | 4 |
| `Rock.Tests.Integration/Core/Model` |  |  | 4 |
| `Rock.Tests.Integration/Finance/CheckScanner` |  |  | 1 |
| `Rock.Tests.Integration/Issues` |  |  | 1 |
| `Rock.Tests.Integration/Reporting/ReportBuilder` |  |  | 2 |
| `Rock.Tests.Integration/Rest` |  |  | 1 |
| `Rock.Tests.Integration/Rest/ControllersTests` |  |  | 3 |
| `Rock.Tests.Integration/Rest/Filters` |  |  | 1 |
| `Rock.Tests.Integration/Security` |  |  | 1 |
| `Rock.Tests.Integration/Web/Controls` |  |  | 1 |
| `Rock.Tests/Blocks/Mobile` |  |  | 1 |
| `Rock.Tests/Blocks/Security` |  |  | 1 |
| `Rock.Tests/Lava/Tags` |  |  | 1 |
| `Rock.Tests/Model` |  |  | 3 |
| `Rock.Tests/Net` |  |  | 3 |
| `Rock.Tests/Rest` |  |  | 3 |
| `Rock.Tests/Rest/Filters` |  | 3 |  |
| `Rock.Tests/Security` |  |  | 2 |
| `Rock.Tests/Slingshot` |  |  | 2 |
| `Rock.Tests/Web` |  |  | 1 |
| `Rock.Tests/Web/UI` |  |  | 1 |
| `Rock.Tests/Web/Utilities` |  |  | 1 |
| `Rock.WebStartup` |  | 3 | 3 |
| `Rock/Blocks` | 1 | 1 | 1 |
| `Rock/Blocks/Types` |  | 9 | 2 |
| `Rock/Bulk/SampleData` |  |  | 2 |
| `Rock/Bus/Transport` |  | 1 |  |
| `Rock/CheckIn` | 1 | 2 | 3 |
| `Rock/CheckIn/v2` |  | 4 | 1 |
| `Rock/ClientService/Core` |  | 2 |  |
| `Rock/Cms` |  | 1 |  |
| `Rock/Cms/Utm` |  |  | 2 |
| `Rock/Communication` |  | 1 | 2 |
| `Rock/Communication/Chat` | 2 |  | 2 |
| `Rock/Communication/Medium` |  | 2 | 3 |
| `Rock/Communication/SmsActions` |  | 1 |  |
| `Rock/Communication/Transport` |  |  | 1 |
| `Rock/Communication/VideoEmbed` | 2 |  | 1 |
| `Rock/Configuration` |  | 1 | 2 |
| `Rock/Constants` |  |  | 2 |
| `Rock/Core/EntitySearch` |  | 1 |  |
| `Rock/Core/Geography` |  | 3 |  |
| `Rock/Data` |  | 20 | 12 |
| `Rock/Data/Interception` |  |  | 3 |
| `Rock/Data/Internal` |  | 4 |  |
| `Rock/Data/Udf` |  |  | 4 |
| `Rock/Extension` |  |  | 1 |
| `Rock/Field` |  |  | 15 |
| `Rock/Field/Types` |  | 3 | 5 |
| `Rock/Financial` |  | 1 | 5 |
| `Rock/Jobs` |  | 80 | 7 |
| `Rock/Jobs/PostUpdateJobs` |  |  | 2 |
| `Rock/Lava` |  | 4 | 9 |
| `Rock/Lava/Blocks` | 6 | 3 | 12 |
| `Rock/Lava/Filters` | 11 | 6 | 4 |
| `Rock/Lava/Helpers` |  | 4 | 1 |
| `Rock/Lava/Shortcodes` | 1 |  | 2 |
| `Rock/MergeTemplates` |  |  | 4 |
| `Rock/Mobile` | 2 |  |  |
| `Rock/Model` |  | 1 |  |
| `Rock/Model/CMS` | 2 | 2 | 10 |
| `Rock/Model/CRM` |  | 11 | 1 |
| `Rock/Model/Communication` |  | 2 |  |
| `Rock/Model/Connection` |  | 9 |  |
| `Rock/Model/Core` |  | 44 | 6 |
| `Rock/Model/Engagement` |  | 1 |  |
| `Rock/Model/Event` |  | 12 |  |
| `Rock/Model/Finance` | 2 | 3 | 1 |
| `Rock/Model/Group` | 1 | 8 | 2 |
| `Rock/Model/LMS` |  | 1 |  |
| `Rock/Model/Prayer` |  | 1 |  |
| `Rock/Model/Reporting` | 1 | 15 | 1 |
| `Rock/Model/Security` |  | 2 | 1 |
| `Rock/Model/Workflow` |  |  | 1 |
| `Rock/Net` |  |  | 7 |
| `Rock/Personalization` |  |  | 1 |
| `Rock/Personalization/PersonalizationRequestFilters` |  |  | 8 |
| `Rock/Plugin` |  |  | 1 |
| `Rock/Polyfills` |  | 1 |  |
| `Rock/Reporting` |  | 5 | 9 |
| `Rock/Reporting/Dashboard` |  |  | 2 |
| `Rock/Reporting/DataFilter` | 3 | 10 | 60 |
| `Rock/Reporting/DataSelect` | 1 | 7 | 63 |
| `Rock/Security` |  | 4 | 5 |
| `Rock/Security/Authentication` | 8 | 6 | 20 |
| `Rock/Storage` |  |  | 1 |
| `Rock/Storage/AssetStorage` | 3 | 2 | 9 |
| `Rock/Storage/Provider` |  | 1 | 1 |
| `Rock/Tasks` |  | 1 |  |
| `Rock/Transactions` |  | 3 | 2 |
| `Rock/Tv` | 3 |  | 1 |
| `Rock/UniversalSearch/IndexComponents` |  | 2 |  |
| `Rock/UniversalSearch/IndexModels` |  |  | 1 |
| `Rock/Utility` |  | 4 | 19 |
| `Rock/Utility/ExtensionMethods` |  | 6 | 9 |
| `Rock/Utility/Settings` |  | 2 |  |
| `Rock/Web` | 1 | 7 | 16 |
| `Rock/Web/Cache` | 2 | 8 | 12 |
| `Rock/Web/HttpModules` |  | 1 | 5 |
| `Rock/Web/UI` |  |  | 3 |
| `Rock/Web/Utilities` |  | 1 | 2 |
| `Rock/WebFarm` |  | 2 | 4 |
| `Rock/Workflow/Action` |  | 5 | 4 |

## Stubs

| Location | Near member | .NET side |
|---|---|---|
| `Rock.Blocks/Cms/CacheManager.cs:364-369` | `SetEnableStatistics` | `throw new System.NotSupportedException( "Updating web.config is not supported...` |
| `Rock.Blocks/Core/DeviceDetail.cs:393-397` | `SaveGeoFence` | `throw new NotImplementedException();` |
| `Rock.Blocks/Core/DeviceDetail.cs:410-414` | `SaveGeoPoint` | `throw new NotImplementedException();` |
| `Rock.Blocks/Core/DeviceDetail.cs:549-554` | `SaveLocations` | `throw new NotImplementedException();` |
| `Rock.Blocks/Core/EntitySearchDetail.cs:531-535` | `Preview` | `throw new NotImplementedException();` |
| `Rock.Blocks/Core/EntitySearchList.cs:416-420` | `Preview` | `throw new NotImplementedException();` |
| `Rock.Blocks/Core/LocationDetail.cs:466-474` | `UpdateEntityFromBox` | `throw new System.NotImplementedException();` |
| `Rock.Blocks/Event/RegistrationDetail.cs:3412-3418` | `IsHostedPaymentSupported` | `return false;` |
| `Rock.Blocks/Finance/ScheduledTransactionEditV2.cs:1571-1680` | `UpdateScheduledTransaction` | `throw new NotSupportedException( "Hosted gateway updates are not supported in...` |
| `Rock.Blocks/Finance/UtilityPaymentEntry.cs:1448-1479` | `GetBoxOptions` | `throw new NotSupportedException( "Hosted gateways are not supported." );` |
| `Rock.Blocks/Finance/UtilityPaymentEntry.cs:1516-1557` | `GetSupportedGateways` | `return new List<SupportedGatewayBag>();` |
| `Rock.Blocks/Security/AccountEntry.cs:620-644` | `AuthenticateUser` | `throw new NotImplementedException();` |
| `Rock.Blocks/Security/PhoneNumberIdentification.cs:506-510` | `AuthenticatePerson` | `throw new NotImplementedException( "Not implemented in this environment." );` |
| `Rock.Blocks/Workflow/WorkflowEntry.cs:1538-1542` | `CheckAndProcessLoginRequired` | `throw new NotImplementedException();` |
| `Rock.Rest/v2/ChatController.cs:56-73` | `Webhook` | `throw new System.NotImplementedException();` |
| `Rock.Rest/v2/TvController.cs:825-829` | `CheckAuthenticationSession` | `throw new NotImplementedException();` |
| `Rock.Rest/v2/TvController.cs:930-984` | `GetCommonLaunchPacket` | `throw new NotImplementedException();` |
| `Rock/Blocks/BlockActionResult.cs:120-208` | `ExecuteAsync` | `throw new NotImplementedException( "HttpContent is not supported in this cont...` |
| `Rock/CheckIn/CheckinManagerHelper.cs:480-491` | `GetCheckinManagerConfigurationFromCookie` | `(empty)` |
| `Rock/Communication/Chat/Stream/StreamChatProvider.cs:841-917` | `UpdatePushNotificationSettingsAsync` | `throw new NotSupportedException( "Stream Chat provider does not support Push ...` |
| `Rock/Communication/Chat/Stream/StreamChatProvider.cs:2283-2343` | `UpdateChatChannelMemberPushPreferencesAsync` | `throw new NotSupportedException( "Stream Chat does not support Push notificat...` |
| `Rock/Communication/VideoEmbed/VimeoVideoEmbed.cs:80-98` | `GetThumbnail` | `return string.Empty;` |
| `Rock/Communication/VideoEmbed/YoutubeEmbed.cs:49-81` | `GetThumbnail` | `return string.Empty;` |
| `Rock/Lava/Blocks/HttpResponse.cs:73-109` | `OnRender` | `throw new NotImplementedException();` |
| `Rock/Lava/Blocks/RenderLavaEndpoint.cs:165-193` | `MergeRequest` | `throw new NotImplementedException();` |
| `Rock/Lava/Blocks/RockEntityDeleteBlock.cs:173-178` | `OnRender` | `throw new NotImplementedException();` |
| `Rock/Lava/Blocks/RockEntityDeleteBlock.cs:658-680` | `GetAttributesFromMarkup` | `throw new NotImplementedException();` |
| `Rock/Lava/Blocks/RockEntityModifyBlock.cs:170-175` | `OnRender` | `throw new NotImplementedException();` |
| `Rock/Lava/Blocks/RockEntityModifyBlock.cs:891-913` | `GetAttributesFromMarkup` | `throw new NotImplementedException();` |
| `Rock/Lava/Filters/LavaFilters.Person.cs:799-1015` | `ZebraPhoto` | `throw new NotImplementedException();` |
| `Rock/Lava/Filters/LavaFilters.cs:2592-2648` | `PageRedirect` | `throw new NotImplementedException();` |
| `Rock/Lava/Filters/LavaFilters.cs:3377-3391` | `AddMetaTagToHead` | `throw new NotImplementedException();` |
| `Rock/Lava/Filters/LavaFilters.cs:3403-3431` | `AddLinkTagToHead` | `throw new NotImplementedException();` |
| `Rock/Lava/Filters/LavaFilters.cs:3442-3479` | `SetPageTitle` | `throw new NotImplementedException();` |
| `Rock/Lava/Filters/LavaFilters.cs:3541-3573` | `WriteCookie` | `throw new NotImplementedException();` |
| `Rock/Lava/Filters/LavaFilters.cs:3583-3618` | `ReadCookie` | `throw new NotImplementedException();` |
| `Rock/Lava/Filters/LavaFilters.cs:3629-3694` | `Client` | `throw new NotImplementedException();` |
| `Rock/Lava/Filters/LavaFilters.cs:3737-3869` | `Page` | `throw new NotImplementedException();` |
| `Rock/Lava/Filters/LavaFilters.cs:3879-3889` | `AddResponseHeader` | `throw new NotImplementedException();` |
| `Rock/Lava/Filters/LavaFilters.cs:4566-4622` | `AddQuickReturn` | `throw new NotImplementedException();` |
| `Rock/Lava/Shortcodes/SankeyDiagramShortcode.cs:306-313` | `OnRender` | `throw new NotImplementedException();` |
| `Rock/Mobile/MobileHelper.cs:67-103` | `GetCurrentApplicationSite` | `return null;` |
| `Rock/Mobile/MobileHelper.cs:234-242` | `GetAuthenticationToken` | `throw new NotImplementedException();` |
| `Rock/Model/CMS/ContentChannelItem/ContentChannelItemService.cs:347-357` | `GetContentLibraryUploadRequest` | `throw new NotImplementedException();` |
| `Rock/Model/CMS/RestController/RestControllerService.cs:66-85` | `RegisterControllers` | `throw new NotImplementedException();` |
| `Rock/Model/Finance/FinancialPersonSavedAccount/FinancialPersonSavedAccountService.cs:287-364` | `CreateCreditCardAccountFromToken` | `throw new NotImplementedException();` |
| `Rock/Model/Finance/FinancialPersonSavedAccount/FinancialPersonSavedAccountService.cs:378-446` | `CreateAchAccountFromToken` | `throw new NotImplementedException();` |
| `Rock/Model/Group/GroupSync/GroupSyncService.cs:357-361` | `SyncGroups` | `throw new NotImplementedException();` |
| `Rock/Model/Reporting/DataView/DataViewService.cs:353-458` | `UpdateDataViewPersistedValues` | `throw new NotImplementedException();` |
| `Rock/Reporting/DataFilter/Group/DistanceFromFilter.cs:198-213` | `GetSelectionFromObsidianComponentData` | `throw new NotImplementedException();` |
| `Rock/Reporting/DataFilter/Person/DistanceFromFilter.cs:184-199` | `GetSelectionFromObsidianComponentData` | `throw new NotImplementedException();` |
| `Rock/Reporting/DataFilter/Person/InLocationGeofenceFilter.cs:158-163` | `GetSelectionFromObsidianComponentData` | `throw new NotImplementedException();` |
| `Rock/Reporting/DataSelect/FormattedFieldSelect.cs:539-550` | `GetNavigationPropertyNames` | `throw new NotImplementedException( "GetNavigationPropertyNames is not impleme...` |
| `Rock/Security/Authentication/ActiveDirectory.cs:178-208` | `ChangePassword` | `throw new NotSupportedException();` |
| `Rock/Security/Authentication/ActiveDirectory.cs:219-237` | `SetPassword` | `throw new NotSupportedException();` |
| `Rock/Security/Authentication/ActiveDirectory.cs:245-310` | `Authenticate` | `throw new NotSupportedException();` |
| `Rock/Security/Authentication/ExternalRedirect/ExternalRedirectStateCookie.cs:63-85` | `Start` | `throw new NotImplementedException();` |
| `Rock/Security/Authentication/ExternalRedirect/ExternalRedirectStateCookie.cs:99-130` | `TryValidate` | `throw new NotImplementedException();` |
| `Rock/Security/Authentication/OidcClient.cs:772-786` | `DeleteResponseCookie` | `throw new NotImplementedException();` |
| `Rock/Security/Authentication/OidcClient.cs:832-843` | `GetRequestCookieValue` | `throw new NotImplementedException();` |
| `Rock/Security/Authentication/OidcClient.cs:853-858` | `SetResponseCookieValue` | `throw new NotImplementedException();` |
| `Rock/Storage/AssetStorage/AzureCloudStorageComponent.cs:571-606` | `GetThumbnail` | `throw new NotImplementedException();` |
| `Rock/Storage/AssetStorage/GoogleCloudStorageComponent.cs:366-400` | `GetThumbnail` | `throw new NotImplementedException();` |
| `Rock/Storage/AssetStorage/GoogleCloudStorageComponent.cs:428-451` | `TranslateRockAssetToGoogleObject` | `throw new NotImplementedException();` |
| `Rock/Tv/TvHelper.cs:54-107` | `GetCurrentApplicationSite` | `throw new System.NotImplementedException();` |
| `Rock/Tv/TvHelper.cs:231-245` | `GetAuthenticationTokenFromPerson` | `throw new System.NotImplementedException();` |
| `Rock/Tv/TvHelper.cs:266-274` | `GetAuthenticationTokenFromUsername` | `throw new System.NotImplementedException();` |
| `Rock/Web/Cache/Entities/FieldTypeCache.cs:207-226` | `IsWebFormChangeNotificationSupported` | `return false;` |
| `Rock/Web/Cache/RockCache.cs:265-294` | `IsCacheBypassRequested` | `return false;` |
| `Rock/Web/PageReference.cs:670-674` | `BuildUrlEncoded` | `throw new NotImplementedException();` |

## Converted blocks by area

### Rock.AI.Agent.Tests/Skills/GroupSkill (2)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.AI.Agent.Tests/Skills/GroupSkill/GroupSkillTests.FindNearbyGroupsForMe.cs:235-239` | `AddPersonWithMappedLocation` | `#if` / `#else` | 1 |
| `Rock.AI.Agent.Tests/Skills/GroupSkill/GroupSkillTests.cs:187-191` | `CreateGroup` | `#if` / `#else` | 1 |

### Rock.Blocks/Cms (4)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Blocks/Cms/ContentChannelItemMetrics.cs:566-570` | `GetViewsOverTime` | `#if` / `#else` | 1 |
| `Rock.Blocks/Cms/ContentChannelItemMetrics.cs:573-578` | `GetViewsOverTime` | `#if` / `#else` | 1 |
| `Rock.Blocks/Cms/MediaElementDetail.cs:870-885` | `LoadIndividualPlays` | `#if` / `#else` | 5 |
| `Rock.Blocks/Cms/PageMenu.cs:209-213` | `Render` | `#if` / `#else` | 1 |

### Rock.Blocks/Communication (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Blocks/Communication/CommunicationEntry.cs:2418-2422` | `UpdateCommunication` | `#if` / `#else` | 1 |

### Rock.Blocks/Connection (8)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Blocks/Connection/ConnectionOpportunityNavigation.cs:497-501` | `LoadConnectionOpportunitySummaries` | `#if` / `#else` | 1 |
| `Rock.Blocks/Connection/ConnectionOpportunityNavigation.cs:504-508` | `LoadConnectionOpportunitySummaries` | `#if` / `#else` | 1 |
| `Rock.Blocks/Connection/ConnectionOpportunityNavigation.cs:513-517` | `LoadConnectionOpportunitySummaries` | `#if` / `#else` | 1 |
| `Rock.Blocks/Connection/ConnectionOpportunityNavigation.cs:658-662` | `LoadRequestsCountsPerDay` | `#if` / `#else` | 1 |
| `Rock.Blocks/Connection/ConnectionOpportunityNavigation.cs:675-679` | `LoadRequestsCountsPerDay` | `#if` / `#else` | 1 |
| `Rock.Blocks/Connection/ConnectionTypeNavigation.cs:356-360` | `LoadConnectionTypeSummaries` | `#if` / `#else` | 1 |
| `Rock.Blocks/Connection/ConnectionTypeNavigation.cs:363-367` | `LoadConnectionTypeSummaries` | `#if` / `#else` | 1 |
| `Rock.Blocks/Connection/ConnectionTypeNavigation.cs:372-376` | `LoadConnectionTypeSummaries` | `#if` / `#else` | 1 |

### Rock.Blocks/Core (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Blocks/Core/ExceptionList.cs:620-624` | `GetExceptionCountsPerDay` | `#if` / `#else` | 1 |

### Rock.Blocks/Engagement (4)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Blocks/Engagement/ConnectionOperationalSnapshot.cs:733-737` | `GetConnectors` | `#if` / `#else` | 1 |
| `Rock.Blocks/Engagement/ConnectionOperationalSnapshot.cs:753-757` | `GetConnectors` | `#if` / `#else` | 1 |
| `Rock.Blocks/Engagement/ConnectionTypeDetail.cs:1805-1817` | `Save` | `#if` / `#else` | 5 |
| `Rock.Blocks/Engagement/StepProgramDetail.cs:2052-2066` | `GetStepFlowParameters` | `#if` / `#else` | 2 |

### Rock.Blocks/Engagement/SignUp (4)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Blocks/Engagement/SignUp/SignUpFinder.cs:1275-1282` | `CalculateDistances` | `#if` / `#else` | 4 |
| `Rock.Blocks/Engagement/SignUp/SignUpFinder.cs:1315-1319` | `CalculateDistances` | `#if` / `#else` | 1 |
| `Rock.Blocks/Engagement/SignUp/SignUpProjectDetail.cs:1104-1128` | `ResolveLocation` | `#if` / `#else` | 9 |
| `Rock.Blocks/Engagement/SignUp/SignUpProjectDetail.cs:1141-1165` | `ResolveLocation` | `#if` / `#else` | 9 |

### Rock.Blocks/Engagement/Steps (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Blocks/Engagement/Steps/StepFlow.cs:273-292` | `GetParameters` | `#if` / `#else` | 6 |

### Rock.Blocks/Finance (3)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Blocks/Finance/ScheduledTransactionEditV2.cs:1228-1306` | `BuildReferencePaymentInfo` | `#if` / `#else` | 2 |
| `Rock.Blocks/Finance/UtilityPaymentEntry.cs:2309-2313` | `SetScheduleAndCommentOptions` | `#if` / `#else` | 1 |
| `Rock.Blocks/Finance/UtilityPaymentEntry.cs:3615-3619` | `GetSchedule` | `#if` / `#else` | 1 |

### Rock.Blocks/Finance/Public (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Blocks/Finance/Public/PublicScheduledTransactionList.cs:397-403` | `BuildItemBag` | `#if` / `#else` | 1 |

### Rock.Blocks/Group (9)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Blocks/Group/GroupDetail.cs:4446-4458` | `ResolveLocationFromBag` | `#if` / `#else` | 5 |
| `Rock.Blocks/Group/GroupDetail.cs:4482-4494` | `ResolveLocationFromBag` | `#if` / `#else` | 5 |
| `Rock.Blocks/Group/GroupFinder.cs:2069-2079` | `GetGroupResults` | `#if` / `#else` | 4 |
| `Rock.Blocks/Group/GroupFinder.cs:2349-2353` | `GetMapMarkers` | `#if` / `#else` | 1 |
| `Rock.Blocks/Group/GroupFinder.cs:2384-2388` |  | `#if` / `#else` | 1 |
| `Rock.Blocks/Group/GroupFinder.cs:2408-2414` | `GetMapMarkers` | `#if` / `#else` | 2 |
| `Rock.Blocks/Group/GroupFinder.cs:2442-2446` | `FilterToFuzzedViewport` | `#if` / `#else` | 1 |
| `Rock.Blocks/Group/GroupTypeMap.cs:313-319` | `GetBag` | `#if` / `#else` | 2 |
| `Rock.Blocks/Group/GroupTypeMap.cs:495-501` | `BuildInfoWindowLocation` | `#if` / `#else` | 2 |

### Rock.Blocks/Mobile/Cms (2)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Blocks/Mobile/Cms/LavaApplicationContent.cs:105-109` | `GetMobileConfigurationValues` | `#if` / `#else` | 1 |
| `Rock.Blocks/Mobile/Cms/LavaApplicationContent.cs:140-144` | `GetInitialContent` | `#if` / `#else` | 1 |

### Rock.Blocks/Reporting (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Blocks/Reporting/TithingOverview.cs:469-473` | `FilterMetricValues` | `#if` / `#else` | 1 |

### Rock.Blocks/Utility (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Blocks/Utility/InternalCommunicationView.cs:474-478` | `GetMetrics` | `#if` / `#else` | 1 |

### Rock.Blocks/Workflow (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Blocks/Workflow/WorkflowEntry.cs:736-740` | `ValidateAttributeValue` | `#if` / `#else` | 1 |

### Rock.NCOA (3)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.NCOA/Ncoa.cs:423-427` | `GetCampusGeoPoints` | `#if` / `#else` | 1 |
| `Rock.NCOA/Ncoa.cs:829-837` | `IsCloseToCampus` | `#if` / `#else` | 3 |
| `Rock.NCOA/Ncoa.cs:843-860` | `IsCloseToCampus` | `#if` / `#else` | 1 |

### Rock.Rest (22)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Rest/ApiControllerBase.cs:64-69` | `ApiControllerBase` | `#if` / `#else` | 1 |
| `Rock.Rest/ApiControllerBase.cs:79-94` | `RockRequestContext` | `#if` / `#else` | 1 |
| `Rock.Rest/ApiControllerBase.cs:126-130` | `GetPerson` | `#if` / `#else` | 1 |
| `Rock.Rest/ApiControllerBase.cs:216-237` | `IsCurrentPersonAuthorized` | `#if` / `#else` | 6 |
| `Rock.Rest/ApiControllerBase.cs:519-523` | `IsTrackedEntity` | `#if` / `#else` | 1 |
| `Rock.Rest/ApprovalFieldGuard.cs:585-589` | `HasContentChanged` | `#if` / `#else` | 1 |
| `Rock.Rest/CrudEndpointHelper.cs:171-175` | `Create` | `#if` / `#else` | 1 |
| `Rock.Rest/CrudEndpointHelper.cs:305-309` | `Create` | `#if` / `#else` | 1 |
| `Rock.Rest/CrudEndpointHelper.cs:320-324` | `Create` | `#if` / `#else` | 1 |
| `Rock.Rest/CrudEndpointHelper.cs:363-367` | `Get` | `#if` / `#else` | 1 |
| `Rock.Rest/CrudEndpointHelper.cs:785-789` | `GetAttributeValues` | `#if` / `#else` | 1 |
| `Rock.Rest/CrudEndpointHelper.cs:936-955` | `Search` | `#if` / `#else` | 9 |
| `Rock.Rest/CrudEndpointHelper.cs:1002-1021` | `Search` | `#if` / `#else` | 9 |
| `Rock.Rest/CrudEndpointHelper.cs:1205-1209` | `CheckAuthorizedAsNewRecord` | `#if` / `#else` | 1 |
| `Rock.Rest/CrudEndpointHelper.cs:1263-1267` | `NoContent` | `#if` / `#else` | 1 |
| `Rock.Rest/CrudEndpointHelper.cs:1277-1283` | `NotFound` | `#if` / `#else` | 1 |
| `Rock.Rest/CrudEndpointHelper.cs:1293-1299` | `Unauthorized` | `#if` / `#else` | 1 |
| `Rock.Rest/CrudEndpointHelper.cs:1309-1313` | `BadRequest` | `#if` / `#else` | 1 |
| `Rock.Rest/CrudEndpointHelper.cs:1323-1332` | `InternalServerError` | `#if` / `#else` | 4 |
| `Rock.Rest/EnableCorsFromOriginAttribute.cs:49-53` | `GetPolicyAsync` | `#if` / `#else` | 1 |
| `Rock.Rest/EnableCorsFromOriginAttribute.cs:55-60` | `GetCorsPolicyAsync` | `#if` / `#else` | 1 |
| `Rock.Rest/EnableCorsFromOriginAttribute.cs:66-74` | `GetCorsPolicyAsync` | `#if` / `#else` | 5 |

### Rock.Rest/Filters (19)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Rest/Filters/AuthenticateAttribute.cs:54-59` | `AuthenticateAttribute` | `#if` / `#else` | 2 |
| `Rock.Rest/Filters/AuthenticateAttribute.cs:88-92` | `OnAuthorization` | `#if` / `#else` | 1 |
| `Rock.Rest/Filters/AuthenticateAttribute.cs:187-191` | `TryAuthenticateFromCurrentPrincipal` | `#if` / `#else` | 1 |
| `Rock.Rest/Filters/AuthenticateAttribute.cs:206-210` | `TryAuthenticateFromCurrentPrincipal` | `#if` / `#else` | 1 |
| `Rock.Rest/Filters/AuthenticateAttribute.cs:330-335` | `TryAuthenticateFromApiKey` | `#if` / `#else` | 1 |
| `Rock.Rest/Filters/AuthenticateAttribute.cs:370-374` | `TryAuthenticateFromApiKey` | `#if` / `#else` | 1 |
| `Rock.Rest/Filters/AuthenticateAttribute.cs:380-384` | `TryAuthenticateFromApiKey` | `#if` / `#else` | 1 |
| `Rock.Rest/Filters/AuthenticateAttribute.cs:441-445` | `TryAuthenticateFromJwt` | `#if` / `#else` | 1 |
| `Rock.Rest/Filters/AuthenticateAttribute.cs:455-459` | `TryAuthenticateFromJwt` | `#if` / `#else` | 1 |
| `Rock.Rest/Filters/AuthenticateAttribute.cs:471-475` | `TryAuthenticateFromJwt` | `#if` / `#else` | 1 |
| `Rock.Rest/Filters/AuthenticateAttribute.cs:502-506` | `ActionHasRequiredScope` | `#if` / `#else` | 1 |
| `Rock.Rest/Filters/AuthenticateAttribute.cs:521-525` | `TryRetrieveHeader` | `#if` / `#else` | 1 |
| `Rock.Rest/Filters/AuthenticateAttribute.cs:591-601` | `TryGetRequestContext` | `#if` / `#else` | 1 |
| `Rock.Rest/Filters/RockCacheabilityAttribute.cs:44-123` | `RockCacheabilityAttribute` | `#if` / `#else` | 24 |
| `Rock.Rest/Filters/SecuredAttribute.cs:54-60` | `SecuredAttribute` | `#if` / `#else` | 2 |
| `Rock.Rest/Filters/SecuredAttribute.cs:107-199` | `OnActionExecutionAsync` | `#if` / `#else` | 13 |
| `Rock.Rest/Filters/SecuredAttribute.cs:212-222` | `GetSecuredItem` | `#if` / `#else` | 3 |
| `Rock.Rest/Filters/SecuredAttribute.cs:280-284` | `IsAuthorized` | `#if` / `#else` | 1 |
| `Rock.Rest/Filters/SecuredAttribute.cs:288-294` | `IsAuthorized` | `#if` / `#else` | 2 |

### Rock.Rest/v2 (68)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Rest/v2/BlockActionsController.cs:114-126` | `BlockActionAsPost` | `#if` / `#else` | 7 |
| `Rock.Rest/v2/BlockActionsController.cs:177-187` | `ProcessAction` | `#if` / `#else` | 4 |
| `Rock.Rest/v2/BlockActionsController.cs:204-208` | `ProcessAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:226-230` | `ProcessAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:240-244` | `ProcessAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:272-276` | `ProcessAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:297-301` | `ProcessAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:314-318` | `ProcessAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:330-334` | `ProcessAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:410-414` | `ProcessAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:421-431` | `ProcessAction` | `#if` / `#else` | 4 |
| `Rock.Rest/v2/BlockActionsController.cs:448-452` | `ProcessAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:457-461` | `ProcessAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:485-496` | `ProcessAction` | `#if` / `#else` | 5 |
| `Rock.Rest/v2/BlockActionsController.cs:528-532` | `InvokeAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:546-550` | `InvokeAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:582-586` | `InvokeAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:618-622` | `InvokeAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:631-635` | `InvokeAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:662-666` | `InvokeAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:673-677` | `InvokeAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:701-705` | `InvokeAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/BlockActionsController.cs:709-713` | `InvokeAction` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/CheckInController.cs:623-627` | `GetPrinterProxy` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/CheckInController.cs:629-633` | `GetPrinterProxy` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/CheckInController.cs:656-688` | `GetPrinterProxy` | `#if` / `#else` | 12 |
| `Rock.Rest/v2/ControlsController.cs:1550-1554` | `AssetManagerDownloadFile` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/ControlsController.cs:5144-5151` | `EmailEditorCreateEmailSection` | `#if` / `#else` | 4 |
| `Rock.Rest/v2/ControlsController.cs:5324-5328` | `EmailEditorUpdateEmailSection` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/ControlsController.cs:5425-5429` | `EmailEditorDeleteEmailSection` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/ControlsController.cs:5827-5834` | `EntityTagListCreatePersonalTag` | `#if` / `#else` | 4 |
| `Rock.Rest/v2/ControlsController.cs:5867-5874` | `EntityTagListCreatePersonalTag` | `#if` / `#else` | 4 |
| `Rock.Rest/v2/ControlsController.cs:6971-6983` | `GeoPickerGetGoogleMapSettings` | `#if` / `#else` | 5 |
| `Rock.Rest/v2/ControlsController.cs:7243-7247` | `GroupMemberRequirementCardGetConfig` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/ControlsController.cs:7390-7394` | `GroupMemberRequirementCardMarkMetManually` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/ControlsController.cs:7475-7479` | `GroupMemberRequirementCardOverrideMarkMet` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/ControlsController.cs:7551-7555` | `GroupMemberRequirementCardRunNotMetWorkflow` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/ControlsController.cs:7700-7704` | `GroupMemberRequirementCardRunWarningWorkflow` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/ControlsController.cs:7901-7905` | `GroupMemberRequirementContainerGetData` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/ControlsController.cs:9618-9622` | `LocationListSaveNewLocation` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/ControlsController.cs:13560-13592` | `InternalServerError` | .NET only | 18 |
| `Rock.Rest/v2/LavaAppController.cs:196-213` | `ProcessEndpoint` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/LavaAppController.cs:272-278` | `CheckCrossSiteForgery` | `#if` / `#else` | 2 |
| `Rock.Rest/v2/LavaAppController.cs:357-361` | `GetApplicationEndpoint` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/LavaAppController.cs:379-383` | `MergeRequest` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/LavaAppController.cs:409-413` | `MergeRequest` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/LavaAppController.cs:517-563` | `LavaContentResult` | .NET only | 28 |
| `Rock.Rest/v2/McpController.cs:126-130` | `PostMcp` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/McpController.cs:133-144` | `PostMcp` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/McpController.cs:194-198` | `PostPublicMcp` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/McpController.cs:205-209` | `PostPublicMcp` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/McpController.cs:212-223` | `PostPublicMcp` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/McpController.cs:228-253` | `PostPublicMcp` | .NET only | 7 |
| `Rock.Rest/v2/TvController.cs:179-183` | `GetTvmlForPage` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/TvController.cs:256-260` | `GetTvmlForPage` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/TvController.cs:301-305` | `PostInteractions` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/TvController.cs:321-325` | `PostInteractions` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/TvController.cs:515-519` | `StartAuthenicationSession` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/TvController.cs:529-533` | `StartAuthenicationSession` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/TvController.cs:597-601` | `StartAuthenicationSession` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/TvController.cs:654-658` | `GetRokuPageComponent` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/TvController.cs:732-736` | `GetRokuPageComponent` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/TvController.cs:789-793` | `CheckAuthenticationSession` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/TvController.cs:799-803` | `CheckAuthenticationSession` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/TvController.cs:884-888` | `GetCommonLaunchPacket` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/TvController.cs:892-896` | `GetCommonLaunchPacket` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/TvController.cs:899-903` | `GetCommonLaunchPacket` | `#if` / `#else` | 1 |
| `Rock.Rest/v2/TvController.cs:1057-1061` | `GetCommonLaunchPacket` | `#if` / `#else` | 1 |

### Rock.Rest/v2/Models (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Rest/v2/Models/PeopleController.cs:322-326` | `FindOrCreatePerson` | `#if` / `#else` | 1 |

### Rock.Slingshot/SlingshotImport (2)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Slingshot/SlingshotImport/SlingshotImporter.cs:525-532` | `DoImportPhotos` | `#if` / `#else` | 1 |
| `Rock.Slingshot/SlingshotImport/SlingshotImporter.cs:753-759` | `GetMimeTypeFromFileName` | `#if` / `#else` | 3 |

### Rock.Tests.Integration/Core/Lava (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Tests.Integration/Core/Lava/Filters/WebFilterTests.cs:611-628` | `GetCurrentRequest` | `#if` / `#else` | 4 |

### Rock.Tests/Rest/Filters (3)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.Tests/Rest/Filters/AuthenticateAttributeTests.cs:305-309` | `OnAuthorization_JwtForPersonSearchKey_SetsPersonWithoutLogin` | `#if` / `#else` | 1 |
| `Rock.Tests/Rest/Filters/AuthenticateAttributeTests.cs:402-436` | `BuildActionContext` | `#if` / `#else` | 8 |
| `Rock.Tests/Rest/Filters/AuthenticateAttributeTests.cs:446-450` | `GetStatusCode` | `#if` / `#else` | 1 |

### Rock.WebStartup (3)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock.WebStartup/RockApplicationStartupHelper.cs:360-373` | `RunApplicationStartupStage1` | `#if` / `#else` | 1 |
| `Rock.WebStartup/RockApplicationStartupHelper.cs:2234-2238` | `Engine_ExceptionEncountered` | `#if` / `#else` | 1 |
| `Rock.WebStartup/RockApplicationStartupHelper.cs:2302-2306` | `IsDevelopmentEnvironment` | `#if` / `#else` | 1 |

### Rock/Blocks (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Blocks/FileBlockActionResult.cs:95-138` | `ExecuteAsync` | `#if` / `#else` | 9 |

### Rock/Blocks/Types (9)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Blocks/Types/Mobile/Connection/ConnectionOpportunityListLegacy.cs:203-209` | `GetConnectionOpportunities` | `#if` / `#else` | 2 |
| `Rock/Blocks/Types/Mobile/Connection/ConnectionOpportunityListLegacy.cs:212-216` | `GetConnectionOpportunities` | `#if` / `#else` | 1 |
| `Rock/Blocks/Types/Mobile/Connection/ConnectionRequestDetailLegacy.cs:1996-2000` | `AddActivity` | `#if` / `#else` | 1 |
| `Rock/Blocks/Types/Mobile/Connection/ConnectionTypeListLegacy.cs:188-194` | `GetConnectionTypes` | `#if` / `#else` | 2 |
| `Rock/Blocks/Types/Mobile/Connection/ConnectionTypeListLegacy.cs:197-201` | `GetConnectionTypes` | `#if` / `#else` | 1 |
| `Rock/Blocks/Types/Mobile/Core/Notes.cs:762-766` | `SaveNote` | `#if` / `#else` | 1 |
| `Rock/Blocks/Types/Mobile/Engagement/OutreachDashboard.cs:247-251` | `GetInitialData` | `#if` / `#else` | 1 |
| `Rock/Blocks/Types/Mobile/Groups/GroupFinder.cs:802-808` | `GetDistances` | `#if` / `#else` | 2 |
| `Rock/Blocks/Types/Mobile/Groups/GroupScheduleUnavailability.cs:150-156` | `GetScheduleContent` | `#if` / `#else` | 2 |

### Rock/Bus/Transport (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Bus/Transport/Component/AzureServiceBus.cs:139-241` | `ConfigureBusResources` | `#if` / `#else` | 29 |

### Rock/CheckIn (2)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/CheckIn/CheckinManagerHelper.cs:454-467` | `SaveCheckinManagerConfigurationToCookie` | `#if` / `#else` | 6 |
| `Rock/CheckIn/CheckinManagerHelper.cs:494-498` | `GetCheckinManagerConfigurationFromCookie` | `#if` / `#else` | 1 |

### Rock/CheckIn/v2 (4)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/CheckIn/v2/DefaultSaveProvider.cs:309-313` | `Checkout` | `#if` / `#else` | 1 |
| `Rock/CheckIn/v2/DefaultSaveProvider.cs:533-537` | `AddOrUpdateAttendance` | `#if` / `#else` | 1 |
| `Rock/CheckIn/v2/Labels/Renderers/ZplLabelRenderer.cs:674-678` | `GetImage` | `#if` / `#else` | 1 |
| `Rock/CheckIn/v2/ProximityDirector.cs:152-156` | `CheckIn` | `#if` / `#else` | 1 |

### Rock/ClientService/Core (2)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/ClientService/Core/Note/NoteClientService.cs:257-261` | `SaveNote` | `#if` / `#else` | 1 |
| `Rock/ClientService/Core/Note/NoteClientService.cs:422-426` | `GetViewableNotes` | `#if` / `#else` | 1 |

### Rock/Cms (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Cms/LavaApplicationRequestHelpers.cs:36-284` | `MaxXmlBodyDepth` | `#if` / `#else` | 43 |

### Rock/Communication (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Communication/Email.cs:177-181` | `NotifyAdmins` | `#if` / `#else` | 1 |

### Rock/Communication/Medium (2)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Communication/Medium/Sms.cs:379-383` | `GetCommunicationId` | `#if` / `#else` | 1 |
| `Rock/Communication/Medium/Sms.cs:475-479` | `GenerateAvailableResponseCodeList` | `#if` / `#else` | 1 |

### Rock/Communication/SmsActions (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Communication/SmsActions/SmsActionCreateConnectionRequest.cs:181-186` | `ProcessMessage` | `#if` / `#else` | 2 |

### Rock/Configuration (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Configuration/HostingSettings.cs:53-63` | `HostingSettings` | `#if` / `#else` | 2 |

### Rock/Core/EntitySearch (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Core/EntitySearch/DynamicLinqCustomTypeProvider.cs:63-67` | `DynamicLinqCustomTypeProvider` | `#if` / `#else` | 1 |

### Rock/Core/Geography (3)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Core/Geography/Classes/GeographyPoint.cs:118-132` | `FromDatabase` | `#if` / `#else` | 5 |
| `Rock/Core/Geography/Classes/GeographyPoint.cs:265-273` | `ToDatabase` | `#if` / `#else` | 4 |
| `Rock/Core/Geography/GeographyHelpers.cs:40-78` | `GetDistanceInMeters` | .NET only | 12 |

### Rock/Data (20)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Data/AttributeValueExpressionVisitor.cs:38-42` | `_checksumMethod` | `#if` / `#else` | 1 |
| `Rock/Data/DbContext.cs:192-231` | `DbContext` | `#if` / `#else` | 14 |
| `Rock/Data/DbContext.cs:381-385` | `SaveChanges` | `#if` / `#else` | 1 |
| `Rock/Data/DbContext.cs:909-913` | `RockPreSave` | `#if` / `#else` | 1 |
| `Rock/Data/DbContext.cs:1508-1514` | `RemoveSavedTrustMarks` | `#if` / `#else` | 1 |
| `Rock/Data/DbContext.cs:1580-1599` |  | `#if` / `#else` | 5 |
| `Rock/Data/DbContext.cs:2256-2280` | `ContextItem` | `#if` / `#else` | 5 |
| `Rock/Data/DbService.cs:72-76` | `GetDataSetFromSqlCommand` | `#if` / `#else` | 1 |
| `Rock/Data/Entity.cs:510-512` | `AdditionalLavaFields` | .NET only | 1 |
| `Rock/Data/NotClientWritableAttribute.cs:102-106` | `RestoreOriginalValues` | `#if` / `#else` | 1 |
| `Rock/Data/NotClientWritableAttribute.cs:134-138` | `ClearValues` | `#if` / `#else` | 1 |
| `Rock/Data/QueryableAttributeValue.cs:110-128` | `IsPersistedValueDirty` | `#if` / `#else` | 1 |
| `Rock/Data/RockContext.cs:327-331` | `OnModelCreating` | `#if` / `#else` | 1 |
| `Rock/Data/RockContext.cs:344-348` | `OnModelCreating` | `#if` / `#else` | 1 |
| `Rock/Data/RockContextAnalytics.cs:47-51` | `RockContextAnalytics` | `#if` / `#else` | 1 |
| `Rock/Data/RockContextReadOnly.cs:55-59` | `RockContextReadOnly` | `#if` / `#else` | 1 |
| `Rock/Data/RockContextReadOnly.cs:72-80` | `RockContextReadOnly` | .NET only | 4 |
| `Rock/Data/Service.cs:533-569` | `GetIds` | `#if` / `#else` | 7 |
| `Rock/Data/Service.cs:928-932` | `ExecuteQuery` | `#if` / `#else` | 1 |
| `Rock/Data/UploadedBinaryFileOnlyAttribute.cs:106-110` | `AreValuesAllowed` | `#if` / `#else` | 1 |

### Rock/Data/Internal (4)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Data/Internal/ListSourceGuard.cs:103-109` | `IsAutoDetectChangesEnabled` | `#if` / `#else` | 2 |
| `Rock/Data/Internal/ListSourceGuard.cs:435-439` | `IsPropertyModified` | `#if` / `#else` | 1 |
| `Rock/Data/Internal/ListSourceGuard.cs:494-502` | `GetStateEntries` | `#if` / `#else` | 3 |
| `Rock/Data/Internal/SqlBulkInsertHelper.cs` (whole file) |  | .NET only | 169 |

### Rock/Field/Types (3)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Field/Types/DecimalRangeFieldType.cs:47-51` | `GetTextValue` | `#if` / `#else` | 1 |
| `Rock/Field/Types/DecimalRangeFieldType.cs:195-243` | `FormatDelimitedValues` | .NET only | 38 |
| `Rock/Field/Types/LocationFieldType.cs:172-180` | `GetPrivateEditValue` | `#if` / `#else` | 3 |

### Rock/Financial (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Financial/TestGateway.cs:116-120` | `TestGateway` | `#if` / `#else` | 1 |

### Rock/Jobs (80)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Jobs/ConnectionRequestWorkflowTriggers.cs:194-198` | `TriggerFutureFollowupWorkFlow` | `#if` / `#else` | 1 |
| `Rock/Jobs/ConnectionRequestWorkflowTriggers.cs:208-212` | `TriggerFutureFollowupWorkFlow` | `#if` / `#else` | 1 |
| `Rock/Jobs/ConnectionRequestsAutomation.cs:354-359` | `ThrowErrors` | `#if` / `#else` | 1 |
| `Rock/Jobs/DataAutomation.cs:204-208` | `GenderAutoFill` | `#if` / `#else` | 1 |
| `Rock/Jobs/DataAutomation.cs:384-388` | `ReactivatePeople` | `#if` / `#else` | 1 |
| `Rock/Jobs/DataAutomation.cs:398-402` | `ReactivatePeople` | `#if` / `#else` | 1 |
| `Rock/Jobs/DataAutomation.cs:582-586` | `InactivatePeople` | `#if` / `#else` | 1 |
| `Rock/Jobs/DataAutomation.cs:597-601` | `InactivatePeople` | `#if` / `#else` | 1 |
| `Rock/Jobs/DataAutomation.cs:910-914` | `UpdateFamilyCampus` | `#if` / `#else` | 1 |
| `Rock/Jobs/DataAutomation.cs:924-928` | `UpdateFamilyCampus` | `#if` / `#else` | 1 |
| `Rock/Jobs/DataAutomation.cs:1242-1246` | `MoveAdultChildren` | `#if` / `#else` | 1 |
| `Rock/Jobs/DataAutomation.cs:1256-1260` | `MoveAdultChildren` | `#if` / `#else` | 1 |
| `Rock/Jobs/DataAutomation.cs:1356-1360` | `UpdatePersonConnectionStatus` | `#if` / `#else` | 1 |
| `Rock/Jobs/DatabaseMaintenance.cs:244-248` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/DatabaseMaintenance.cs:269-273` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/DatabaseMaintenance.cs:288-292` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/DatabaseMaintenance.cs:351-355` | `IntegrityCheck` | `#if` / `#else` | 1 |
| `Rock/Jobs/GroupLeaderAbsenceNotifications.cs:123-127` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/GroupLeaderPendingNotifications.cs:232-237` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/JobPulse.cs:113-117` | `UpdateScheduledJobs` | `#if` / `#else` | 1 |
| `Rock/Jobs/JobPulse.cs:123-127` | `UpdateScheduledJobs` | `#if` / `#else` | 1 |
| `Rock/Jobs/JobPulse.cs:149-153` | `errorSchedulingStatus` | `#if` / `#else` | 1 |
| `Rock/Jobs/JobPulse.cs:177-181` | `UpdateScheduledJobs` | `#if` / `#else` | 1 |
| `Rock/Jobs/JobPulse.cs:186-190` | `UpdateScheduledJobs` | `#if` / `#else` | 1 |
| `Rock/Jobs/JobPulse.cs:208-212` | `errorSchedulingStatus` | `#if` / `#else` | 1 |
| `Rock/Jobs/JobPulse.cs:231-235` | `errorReschedulingStatus` | `#if` / `#else` | 1 |
| `Rock/Jobs/JobPulse.cs:236-240` | `errorReschedulingStatus` | `#if` / `#else` | 1 |
| `Rock/Jobs/ProcessBIAnalytics.cs:272-277` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/ProcessBIAnalytics.cs:294-299` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/ProcessWorkflows.cs:80-84` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/RockCleanup.cs:1309-1313` | `EnsureWorkflowsStatus` | `#if` / `#else` | 1 |
| `Rock/Jobs/RockCleanup.cs:1340-1344` | `CleanUpWorkflows` | `#if` / `#else` | 1 |
| `Rock/Jobs/RockCleanup.cs:1405-1409` | `CleanUpWorkflowLogs` | `#if` / `#else` | 1 |
| `Rock/Jobs/RockCleanup.cs:1494-1529` | `CleanCachedFileDirectories` | `#if` / `#else` | 11 |
| `Rock/Jobs/RockJob.cs:299-312` |  | `#if` / `#else` | 5 |
| `Rock/Jobs/RockJobListener.cs:92-109` | `JobToBeExecuted` | `#if` / `#else` | 1 |
| `Rock/Jobs/RockJobListener.cs:196-198` | `JobToBeExecuted` | .NET only | 1 |
| `Rock/Jobs/RockJobListener.cs:201-253` | `JobExecutionVetoed` | `#if` / `#else` | 14 |
| `Rock/Jobs/RockJobListener.cs:255-268` | `JobWasExecuted` | `#if` / `#else` | 1 |
| `Rock/Jobs/RockJobListener.cs:302-306` | `JobWasExecuted` | `#if` / `#else` | 1 |
| `Rock/Jobs/RockJobListener.cs:470-472` | `JobWasExecuted` | .NET only | 1 |
| `Rock/Jobs/RockJobStatusHelper.cs:171-178` | `IsWrapperException` | `#if` / `#else` | 1 |
| `Rock/Jobs/RockTriggerListener.cs:81-95` | `VetoJobExecution` | `#if` / `#else` | 1 |
| `Rock/Jobs/RockTriggerListener.cs:236-261` | `TriggerFired` | `#if` / `#else` | 4 |
| `Rock/Jobs/RockTriggerListener.cs:263-287` | `TriggerMisfired` | `#if` / `#else` | 4 |
| `Rock/Jobs/RunNowRockJobListener.cs:65-69` | `JobExecutionVetoed` | `#if` / `#else` | 1 |
| `Rock/Jobs/RunNowRockJobListener.cs:82-86` | `JobExecutionVetoed` | `#if` / `#else` | 1 |
| `Rock/Jobs/RunNowRockJobListener.cs:90-94` | `JobWasExecuted` | `#if` / `#else` | 1 |
| `Rock/Jobs/RunNowRockJobListener.cs:107-111` | `JobWasExecuted` | `#if` / `#else` | 1 |
| `Rock/Jobs/RunSQL.cs:94-99` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendAssessmentReminders.cs:146-154` | `Execute` | `#if` / `#else` | 3 |
| `Rock/Jobs/SendAssessmentReminders.cs:192-197` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendAttendanceReminders.cs:525-530` | `HandleErrorMessages` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendBirthdayEmail.cs:157-162` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendCommunications.cs:184-188` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendCommunications.cs:309-313` | `SendEmailMetricsReminders` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendDataViewEmail.cs:117-122` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendDataViewEmail.cs:160-165` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendFollowingEvents.cs:325-329` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendFollowingEvents.cs:439-443` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendFollowingSuggestions.cs:229-233` | `PersonAliasService` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendFollowingSuggestions.cs:312-316` | `PersonAliasService` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendGroupAttendanceDigest.cs:131-135` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendGroupEmail.cs:158-163` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendGroupRequirementsNotification.cs:356-361` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendGroupScheduleNotifications.cs:200-204` | `SendGroupScheduleConfirmationCommunications` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendGroupScheduleNotifications.cs:291-295` | `SendGroupScheduleReminderCommunications` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendLearningNotifications.cs:216-220` | `SendAnnouncements` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendLearningNotifications.cs:730-734` | `SendNotificationForPerson` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendNoteNotifications.cs:236-241` | `ExecuteInternal` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendPrayerComments.cs:375-381` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendRegistrationPaymentReminders.cs:108-112` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendRegistrationPaymentReminders.cs:164-169` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendRegistrationReminders.cs:165-170` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/SendRsvpReminders.cs:98-102` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/StepsAutomation.cs:499-504` | `ThrowErrors` | `#if` / `#else` | 1 |
| `Rock/Jobs/UpdateAnalyticsSourcePostalCode.cs:152-158` | `Execute` | `#if` / `#else` | 2 |
| `Rock/Jobs/UpdateAnalyticsSourcePostalCode.cs:178-182` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/UpdatePersistedDatasets.cs:92-96` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Jobs/UpdatePersistedDataviews.cs:115-119` | `Execute` | `#if` / `#else` | 1 |

### Rock/Lava (4)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Lava/LavaHelper.cs:108-112` | `GetCommonMergeFields` | `#if` / `#else` | 1 |
| `Rock/Lava/LavaHelper.cs:337-345` | `GetCurrentPerson` | `#if` / `#else` | 1 |
| `Rock/Lava/LavaService.cs:626-637` | `GetWebTemplateCacheKey` | `#if` / `#else` | 1 |
| `Rock/Lava/WebsiteLavaHost.cs:39-64` | `GetCurrentRequest` | `#if` / `#else` | 4 |

### Rock/Lava/Blocks (3)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Lava/Blocks/AdaptiveMessageBlock.cs:208-212` | `OnRender` | `#if` / `#else` | 1 |
| `Rock/Lava/Blocks/JavascriptBlock.cs:160-186` | `ResolveRockUrl` | `#if` / `#else` | 1 |
| `Rock/Lava/Blocks/SqlBlock.cs:147-153` | `OnRender` | `#if` / `#else` | 2 |

### Rock/Lava/Filters (6)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Lava/Filters/LavaFilters.Person.cs:609-613` | `Address` | `#if` / `#else` | 1 |
| `Rock/Lava/Filters/LavaFilters.Person.cs:624-628` | `Address` | `#if` / `#else` | 1 |
| `Rock/Lava/Filters/LavaFilters.Person.cs:639-643` | `Address` | `#if` / `#else` | 1 |
| `Rock/Lava/Filters/LavaFilters.cs:3910-3915` | `PageParameter` | `#if` / `#else` | 1 |
| `Rock/Lava/Filters/LavaFilters.cs:3951-3955` | `SetUrlParameter` | `#if` / `#else` | 1 |
| `Rock/Lava/Filters/LavaFilters.cs:5758-5767` | `GetResized` | `#if` / `#else` | 1 |

### Rock/Lava/Helpers (4)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Lava/Helpers/LavaPersonalizationHelper.cs:52-59` | `GetCurrentRequest` | `#if` / `#else` | 2 |
| `Rock/Lava/Helpers/LavaPersonalizationHelper.cs:87-100` | `GetPersonalizationSegmentIdListForPersonFromContextCookie` | `#if` / `#else` | 4 |
| `Rock/Lava/Helpers/LavaPersonalizationHelper.cs:142-160` | `SetPersonalizationSegmentsForContext` | `#if` / `#else` | 1 |
| `Rock/Lava/Helpers/LavaPersonalizationHelper.cs:204-245` | `GetPersonalizationRequestFilterIdList` | `#if` / `#else` | 5 |

### Rock/Model (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Model/DbGeographyConverter.cs:28-82` | `DbGeographyConverter` | `#if` / `#else` | 1 |

### Rock/Model/CMS (2)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Model/CMS/BlockType/BlockTypeService.cs:93-98` | `VerifyBlockTypeInstanceProperties` | `#if` / `#else` | 1 |
| `Rock/Model/CMS/BlockType/BlockTypeService.cs:689-693` | `BlockTypesToDisplay` | `#if` / `#else` | 1 |

### Rock/Model/CRM (11)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Model/CRM/Person/Person.Logic.cs:1647-1651` | `GetPersonPhotoUrl` | `#if` / `#else` | 1 |
| `Rock/Model/CRM/Person/PersonExtensionMethods.cs:499-507` | `WhereAgeRange` | `#if` / `#else` | 3 |
| `Rock/Model/CRM/Person/PersonService.cs:2249-2320` | `GetGroupMembers` | `#if` / `#else` | 26 |
| `Rock/Model/CRM/Person/PersonService.cs:3321-3325` | `GetSpouse` | `#if` / `#else` | 1 |
| `Rock/Model/CRM/Person/PersonService.cs:3411-3421` | `GetSpousesFullName` | `#if` / `#else` | 4 |
| `Rock/Model/CRM/Person/PersonService.cs:4034-4038` | `UpdateBirthDateAll` | `#if` / `#else` | 1 |
| `Rock/Model/CRM/Person/PersonService.cs:4832-4836` | `UpdatePersonsPrimaryFamily` | `#if` / `#else` | 1 |
| `Rock/Model/CRM/Person/PersonService.cs:4875-4879` | `UpdateGivingId` | `#if` / `#else` | 1 |
| `Rock/Model/CRM/Person/PersonService.cs:4906-4910` | `UpdateGivingIdAll` | `#if` / `#else` | 1 |
| `Rock/Model/CRM/Person/PersonService.cs:4972-4976` | `UpdatePersonGivingLeaderId` | `#if` / `#else` | 1 |
| `Rock/Model/CRM/UserLogin/UserLogin.Logic.cs:190-205` | `GetCurrentUserName` | `#if` / `#else` | 5 |

### Rock/Model/Communication (2)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Model/Communication/SmsAction/SmsActionService.cs:521-528` | `LogIfError` | `#if` / `#else` | 2 |
| `Rock/Model/Communication/SmsAction/SmsActionService.cs:542-549` | `LogIfError` | `#if` / `#else` | 2 |

### Rock/Model/Connection (9)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Model/Connection/ConnectionOpportunity/ConnectionOpportunity.Logic.cs:134-168` | `GetPhotoUrl` | .NET only | 22 |
| `Rock/Model/Connection/ConnectionType/ConnectionTypeService.cs:329-333` | `GetConnectionRequestHealthSnapshot` | `#if` / `#else` | 1 |
| `Rock/Model/Connection/ConnectionType/ConnectionTypeService.cs:336-340` | `GetConnectionRequestHealthSnapshot` | `#if` / `#else` | 1 |
| `Rock/Model/Connection/ConnectionType/ConnectionTypeService.cs:346-350` | `GetConnectionRequestHealthSnapshot` | `#if` / `#else` | 1 |
| `Rock/Model/Connection/ConnectionType/ConnectionTypeService.cs:481-485` | `GetConnectionRequestUpcomingFollowUpWindows` | `#if` / `#else` | 1 |
| `Rock/Model/Connection/ConnectionType/ConnectionTypeService.cs:599-603` | `GetConnectionRequestCompletionMetricsSummary` | `#if` / `#else` | 1 |
| `Rock/Model/Connection/ConnectionType/ConnectionTypeService.cs:613-617` | `GetConnectionRequestCompletionMetricsSummary` | `#if` / `#else` | 1 |
| `Rock/Model/Connection/ConnectionType/ConnectionTypeService.cs:798-802` | `GetConnectionRequestCompletionMetricsAggregateSummary` | `#if` / `#else` | 1 |
| `Rock/Model/Connection/ConnectionType/ConnectionTypeService.cs:812-816` | `GetConnectionRequestCompletionMetricsAggregateSummary` | `#if` / `#else` | 1 |

### Rock/Model/Core (44)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Model/Core/AttributeMatrixItem/AttributeMatrixItem.Logic.cs:118-122` | `BuildHistoryItems` | `#if` / `#else` | 1 |
| `Rock/Model/Core/AttributeValue/AttributeValue.Logic.cs:503-507` | `GetRootMatrixAttributeValue` | `#if` / `#else` | 1 |
| `Rock/Model/Core/AttributeValue/AttributeValue.Logic.cs:516-520` | `GetRootMatrixAttributeValue` | `#if` / `#else` | 1 |
| `Rock/Model/Core/AttributeValue/AttributeValue.SaveHook.cs:89-93` | `PreSave` | `#if` / `#else` | 1 |
| `Rock/Model/Core/AttributeValue/AttributeValueService.cs:158-162` | `UpdateAllValueAsDateTimeFromTextValue` | `#if` / `#else` | 1 |
| `Rock/Model/Core/BinaryFile/BinaryFile.SaveHook.cs:191-195` | `PreSave` | `#if` / `#else` | 1 |
| `Rock/Model/Core/Device/DeviceService.cs:79-83` | `GetDevicesByGeocode` | `#if` / `#else` | 1 |
| `Rock/Model/Core/Document/Document.cs:137-141` | `BinaryFileId` | .NET only | 2 |
| `Rock/Model/Core/ExceptionLog/ExceptionLogService.cs:212-222` | `LogException` | .NET only | 4 |
| `Rock/Model/Core/InteractionSessionLocation/InteractionSessionLocation.cs:150-154` | `GeoPoint` | `#if` / `#else` | 1 |
| `Rock/Model/Core/Location/Location.Logic.cs:84-94` | `set` | `#if` / `#else` | 4 |
| `Rock/Model/Core/Location/Location.Logic.cs:103-113` | `set` | `#if` / `#else` | 4 |
| `Rock/Model/Core/Location/Location.Logic.cs:170-180` | `GeoFenceCoordinates` | `#if` / `#else` | 3 |
| `Rock/Model/Core/Location/Location.Logic.cs:198-202` | `Latitude` | `#if` / `#else` | 1 |
| `Rock/Model/Core/Location/Location.Logic.cs:217-221` | `Longitude` | `#if` / `#else` | 1 |
| `Rock/Model/Core/Location/Location.Logic.cs:277-284` | `SetLocationPointFromLatLong` | `#if` / `#else` | 4 |
| `Rock/Model/Core/Location/Location.Logic.cs:345-367` | `ToString` | `#if` / `#else` | 9 |
| `Rock/Model/Core/Location/Location.Logic.cs:397-408` | `GetGeoPoint` | `#if` / `#else` | 6 |
| `Rock/Model/Core/Location/Location.Logic.cs:437-441` | `GetGeographySqlParameter` | `#if` / `#else` | 1 |
| `Rock/Model/Core/Location/Location.Logic.cs:523-537` | `EncodeGooglePolygon` | `#if` / `#else` | 5 |
| `Rock/Model/Core/Location/Location.cs:102-106` | `GeoPoint` | `#if` / `#else` | 1 |
| `Rock/Model/Core/Location/Location.cs:121-125` | `GeoFence` | `#if` / `#else` | 1 |
| `Rock/Model/Core/Location/Location.cs:435-437` | `Devices` | .NET only | 1 |
| `Rock/Model/Core/Location/LocationService.cs:319-323` | `GetByGeoPoint` | `#if` / `#else` | 1 |
| `Rock/Model/Core/Location/LocationService.cs:325-340` | `GetByGeoPoint` | .NET only | 4 |
| `Rock/Model/Core/Location/LocationService.cs:346-350` | `GetByGeoPoint` | `#if` / `#else` | 1 |
| `Rock/Model/Core/Location/LocationService.cs:383-387` | `GetByGeoFence` | `#if` / `#else` | 1 |
| `Rock/Model/Core/Location/LocationService.cs:389-396` | `GetByGeoFence` | .NET only | 4 |
| `Rock/Model/Core/Location/LocationService.cs:402-406` | `GetByGeoFence` | `#if` / `#else` | 1 |
| `Rock/Model/Core/Location/MapItem.cs:99-103` | `MapItem` | `#if` / `#else` | 1 |
| `Rock/Model/Core/Location/MapItem.cs:108-114` | `MapItem` | `#if` / `#else` | 3 |
| `Rock/Model/Core/Note/Note.SaveHook.cs:150-154` | `RunAIApproval` | `#if` / `#else` | 1 |
| `Rock/Model/Core/PersonToken/PersonToken.WebForms.cs:39-64` | `ObfuscateRockMagicToken` | `#if` / `#else` | 10 |
| `Rock/Model/Core/Reminder/ReminderService.cs:267-271` | `GetActiveReminders` | `#if` / `#else` | 1 |
| `Rock/Model/Core/Schedule/Schedule.cs:211-213` | `GroupLocations` | .NET only | 1 |
| `Rock/Model/Core/Schedule/ScheduleService.cs:349-353` | `BulkDeleteScheduleDates` | `#if` / `#else` | 1 |
| `Rock/Model/Core/ServiceJob/ServiceJobService.cs:105-109` | `RunNowAsync` | `#if` / `#else` | 1 |
| `Rock/Model/Core/ServiceJob/ServiceJobService.cs:155-159` | `RunNowAsync` | `#if` / `#else` | 1 |
| `Rock/Model/Core/ServiceJob/ServiceJobService.cs:174-178` | `RunNowAsync` | `#if` / `#else` | 1 |
| `Rock/Model/Core/ServiceJob/ServiceJobService.cs:185-189` | `RunNowAsync` | `#if` / `#else` | 1 |
| `Rock/Model/Core/ServiceJob/ServiceJobService.cs:471-475` | `ShutdownQuartzScheduler` | `#if` / `#else` | 1 |
| `Rock/Model/Core/ServiceJob/ServiceJobService.cs:484-488` | `InitializeJobScheduler` | `#if` / `#else` | 1 |
| `Rock/Model/Core/ServiceJob/ServiceJobService.cs:494-498` | `InitializeJobScheduler` | `#if` / `#else` | 1 |
| `Rock/Model/Core/ServiceJob/ServiceJobService.cs:520-524` | `ErrorLoadingStatus` | `#if` / `#else` | 1 |

### Rock/Model/Engagement (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Model/Engagement/StreakType/StreakTypeService.cs:1795-1799` | `HandleInteractionRecord` | `#if` / `#else` | 1 |

### Rock/Model/Event (12)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Model/Event/Attendance/AttendanceService.cs:4147-4151` | `GetAttendanceWithSummaryDateTime` | `#if` / `#else` | 1 |
| `Rock/Model/Event/Attendance/AttendanceService.cs:4159-4163` | `GetAttendanceWithSummaryDateTime` | `#if` / `#else` | 1 |
| `Rock/Model/Event/EventCalendar/EventCalendar.cs:106-118` | `EventCalendarItems` | `#if` / `#else` | 4 |
| `Rock/Model/Event/EventItem/EventItem.cs:159-172` | `EventCalendarItems` | `#if` / `#else` | 4 |
| `Rock/Model/Event/EventItem/EventItem.cs:198-210` | `EventItemAudiences` | `#if` / `#else` | 4 |
| `Rock/Model/Event/InteractiveExperienceAnswer/InteractiveExperienceAnswerService.cs:120-124` | `RecordActionResponse` | `#if` / `#else` | 1 |
| `Rock/Model/Event/InteractiveExperienceOccurrence/InteractiveExperienceOccurrenceService.cs:536-540` | `GetValidOccurrences` | `#if` / `#else` | 1 |
| `Rock/Model/Event/InteractiveExperienceOccurrence/InteractiveExperienceOccurrenceService.cs:546-553` | `GetValidOccurrences` | `#if` / `#else` | 4 |
| `Rock/Model/Event/RegistrationSession/RegistrationSessionService.cs:67-71` | `TryToRenewSession` | `#if` / `#else` | 1 |
| `Rock/Model/Event/RegistrationSession/RegistrationSessionService.cs:194-198` | `CreateOrUpdateSession` | `#if` / `#else` | 1 |
| `Rock/Model/Event/RegistrationTemplate/RegistrationTemplate.cs:938-950` | `Instances` | `#if` / `#else` | 4 |
| `Rock/Model/Event/RegistrationTemplate/RegistrationTemplate.cs:961-973` | `Forms` | `#if` / `#else` | 4 |

### Rock/Model/Finance (3)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Model/Finance/BenevolenceRequest/BenevolenceRequest.cs:262-266` | `BenevolenceRequest` | `#if` / `#else` | 1 |
| `Rock/Model/Finance/BenevolenceRequest/BenevolenceRequest.cs:337-349` | `BenevolenceResults` | `#if` / `#else` | 4 |
| `Rock/Model/Finance/FinancialScheduledTransaction/FinancialScheduledTransactionService.cs:51-55` | `Get` | `#if` / `#else` | 1 |

### Rock/Model/Group (8)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Model/Group/Group/Group.SaveHook.cs:352-356` | `UpdateGroupMembersActiveStatusFromGroupStatus` | `#if` / `#else` | 1 |
| `Rock/Model/Group/Group/Group.SaveHook.cs:400-404` | `UpdateGroupMembersArchivedValueFromGroupArchivedValue` | `#if` / `#else` | 1 |
| `Rock/Model/Group/Group/GroupService.cs:296-300` | `GetGeofencedFamilies` | `#if` / `#else` | 1 |
| `Rock/Model/Group/GroupLocation/GroupLocationService.cs:92-96` | `GetMappedLocationsByGeofences` | `#if` / `#else` | 1 |
| `Rock/Model/Group/GroupRequirement/GroupRequirement.Logic.cs:350-354` | `PersonQueryableMeetsGroupRequirement` | `#if` / `#else` | 1 |
| `Rock/Model/Group/GroupRequirement/GroupRequirement.Logic.cs:538-542` | `UpdateGroupMemberRequirementResult` | `#if` / `#else` | 1 |
| `Rock/Model/Group/GroupSync/GroupSyncServiceExtensions.cs:58-62` | `NeedToBeSynced` | `#if` / `#else` | 1 |
| `Rock/Model/Group/PersonScheduleExclusion/PersonScheduleExclusionService.Partial.cs:50-54` | `IsExclusionDate` | `#if` / `#else` | 1 |

### Rock/Model/LMS (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Model/LMS/LearningCourse/LearningCourseService.cs:483-487` | `GetPublicCourses` | `#if` / `#else` | 1 |

### Rock/Model/Prayer (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Model/Prayer/PrayerRequest/PrayerRequestService.cs:873-877` | `FilterByRecentlyPrayedFor` | `#if` / `#else` | 1 |

### Rock/Model/Reporting (15)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Model/Reporting/AnalyticsSourceDate/AnalyticsSourceDate.Logic.cs:171-175` | `GenerateAnalyticsSourceDateData` | `#if` / `#else` | 1 |
| `Rock/Model/Reporting/AnalyticsSourceDate/AnalyticsSourceDate.Logic.cs:341-345` | `GenerateAnalyticsSourceDateData` | `#if` / `#else` | 1 |
| `Rock/Model/Reporting/AnalyticsSourceDate/AnalyticsSourceDate.Logic.cs:348-352` | `GenerateAnalyticsSourceDateData` | `#if` / `#else` | 1 |
| `Rock/Model/Reporting/AnalyticsSourcePostalCode/AnalyticsSourcePostalCode.Logic.cs:107-112` | `SaveBoundaryAndCensusData` | `#if` / `#else` | 1 |
| `Rock/Model/Reporting/AnalyticsSourcePostalCode/AnalyticsSourcePostalCode.Logic.cs:127-132` | `SaveBoundaryAndCensusData` | `#if` / `#else` | 1 |
| `Rock/Model/Reporting/AnalyticsSourcePostalCode/AnalyticsSourcePostalCode.Logic.cs:172-224` | `GetZipCodeCensusData` | `#if` / `#else` | 1 |
| `Rock/Model/Reporting/AnalyticsSourcePostalCode/AnalyticsSourcePostalCode.Logic.cs:344-354` | `CalculateGeoFence` | `#if` / `#else` | 2 |
| `Rock/Model/Reporting/DataView/DataView.Logic.cs:212-216` | `GetDbContext` | `#if` / `#else` | 1 |
| `Rock/Model/Reporting/DataView/DataView.Logic.cs:528-532` | `GetQuery` | `#if` / `#else` | 1 |
| `Rock/Model/Reporting/DataViewFilter/DataViewFilter.cs:157-167` | `ChildFilters` | `#if` / `#else` | 4 |
| `Rock/Model/Reporting/Metric/MetricService.cs:75-79` | `EnsureMetricAnalyticsViews` | `#if` / `#else` | 1 |
| `Rock/Model/Reporting/Metric/MetricService.cs:176-182` | `EnsureMetricAnalyticsViews` | `#if` / `#else` | 2 |
| `Rock/Model/Reporting/Metric/MetricService.cs:187-191` | `EnsureMetricAnalyticsViews` | `#if` / `#else` | 1 |
| `Rock/Model/Reporting/Metric/MetricService.cs:198-202` | `EnsureMetricAnalyticsViews` | `#if` / `#else` | 1 |
| `Rock/Model/Reporting/Report/Report.WebForms.cs:316-320` | `GetQueryable` | `#if` / `#else` | 1 |

### Rock/Model/Security (2)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Model/Security/RemoteAuthenticationSessionExtensions.cs:136-140` | `WhereUsingCode` | `#if` / `#else` | 1 |
| `Rock/Model/Security/RemoteAuthenticationSessionExtensions.cs:161-165` | `WhereIsActive` | `#if` / `#else` | 1 |

### Rock/Polyfills (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Polyfills/EFSqlFunctions.cs` (whole file) |  | .NET only | 9 |

### Rock/Reporting (5)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Reporting/DataViewQueryBuilder.cs:245-249` | `GetDataViewQuery` | `#if` / `#else` | 1 |
| `Rock/Reporting/DataViewQueryBuilder.cs:685-689` | `GetDbContextForDataView` | `#if` / `#else` | 1 |
| `Rock/Reporting/DataViewQueryBuilder.cs:697-701` | `GetDbContextForDataView` | `#if` / `#else` | 1 |
| `Rock/Reporting/DataViewQueryBuilder.cs:711-715` | `GetServiceForEntityType` | `#if` / `#else` | 1 |
| `Rock/Reporting/GetQueryableOptions.cs:33-37` | `DbContext` | `#if` / `#else` | 1 |

### Rock/Reporting/DataFilter (10)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Reporting/DataFilter/Person/AgeFilter.cs:319-336` | `GetExpression` | `#if` / `#else` | 9 |
| `Rock/Reporting/DataFilter/Person/AttendanceCampusFilter.cs:471-479` | `GetExpression` | `#if` / `#else` | 1 |
| `Rock/Reporting/DataFilter/Person/GivingAmountFilter.cs:726-734` | `ParseFromLegacyConfig` | `#if` / `#else` | 1 |
| `Rock/Reporting/DataFilter/Person/GroupTypeAttendanceFilter.cs:412-420` | `GetExpression` | `#if` / `#else` | 1 |
| `Rock/Reporting/DataFilter/Person/GroupTypeFirstAttendanceFilter.cs:384-394` | `GetExpression` | `#if` / `#else` | 3 |
| `Rock/Reporting/DataFilter/Person/InLocationGeofenceFilter.cs:345-349` | `GetExpression` | `#if` / `#else` | 1 |
| `Rock/Reporting/DataFilter/Person/InLocationGeofenceFilter.cs:356-360` | `GetExpression` | `#if` / `#else` | 1 |
| `Rock/Reporting/DataFilter/Person/InRegistrationInstanceRegistrationTemplateFilter.cs:172-176` | `FormatSelection` | `#if` / `#else` | 1 |
| `Rock/Reporting/DataFilter/Person/InRegistrationInstanceRegistrationTemplateFilter.cs:185-192` | `FormatSelection` | `#if` / `#else` | 1 |
| `Rock/Reporting/DataFilter/Person/InRegistrationInstanceRegistrationTemplateFilter.cs:205-215` | `FormatSelection` | `#if` / `#else` | 4 |

### Rock/Reporting/DataSelect (7)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Reporting/DataSelect/Group/DistanceFromSelect.cs:244-249` | `GetSelectionFromObsidianComponentData` | `#if` / `#else` | 2 |
| `Rock/Reporting/DataSelect/Group/DistanceFromSelect.cs:255-260` | `GetSelectionFromObsidianComponentData` | `#if` / `#else` | 2 |
| `Rock/Reporting/DataSelect/Group/DistanceFromSelect.cs:316-320` | `GetExpression` | `#if` / `#else` | 1 |
| `Rock/Reporting/DataSelect/Person/DistanceFromSelect.cs:244-249` | `GetSelectionFromObsidianComponentData` | `#if` / `#else` | 2 |
| `Rock/Reporting/DataSelect/Person/DistanceFromSelect.cs:255-260` | `GetSelectionFromObsidianComponentData` | `#if` / `#else` | 2 |
| `Rock/Reporting/DataSelect/Person/DistanceFromSelect.cs:333-337` | `GetExpression` | `#if` / `#else` | 1 |
| `Rock/Reporting/DataSelect/Person/PhotoSelect.cs:213-217` | `GetExpression` | `#if` / `#else` | 1 |

### Rock/Security (4)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Security/Authorization.cs:1111-1115` | `GetUnsecurePersonIdentifier` | `#if` / `#else` | 1 |
| `Rock/Security/Encryption.cs:98-132` | `_oldDataEncryptionKeyBytes` | `#if` / `#else` | 7 |
| `Rock/Security/Encryption.cs:182-187` | `GetDataEncryptionKey` | `#if` / `#else` | 1 |
| `Rock/Security/Encryption.cs:1175-1180` | `GetSHA1Hash` | `#if` / `#else` | 1 |

### Rock/Security/Authentication (6)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Security/Authentication/Database.cs:105-109` | `Database` | `#if` / `#else` | 1 |
| `Rock/Security/Authentication/Database.cs:119-134` | `Database` | `#if` / `#else` | 4 |
| `Rock/Security/Authentication/Facebook.cs:556-560` | `Authenticate` | `#if` / `#else` | 1 |
| `Rock/Security/Authentication/Google.cs:491-495` | `Authenticate` | `#if` / `#else` | 1 |
| `Rock/Security/Authentication/OidcClient.cs:712-716` | `Authenticate` | `#if` / `#else` | 1 |
| `Rock/Security/Authentication/Twitter.cs:449-453` | `Authenticate` | `#if` / `#else` | 1 |

### Rock/Storage/AssetStorage (2)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Storage/AssetStorage/AssetStorageComponent.cs:445-464` | `GetFileTypeIcon` | `#if` / `#else` | 1 |
| `Rock/Storage/AssetStorage/FileSystemComponent.cs:922-934` | `GetRootUrl` | `#if` / `#else` | 6 |

### Rock/Storage/Provider (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Storage/Provider/AzureBlobStorage.cs:129-133` | `SaveContent` | `#if` / `#else` | 1 |

### Rock/Tasks (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Tasks/UpdatePersonAliasPersonalizationData.cs:53-57` | `Execute` | `#if` / `#else` | 1 |

### Rock/Transactions (3)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Transactions/BenevolenceRequestChangeTransaction.cs:55-59` | `BenevolenceRequestChangeTransaction` | `#if` / `#else` | 1 |
| `Rock/Transactions/IdentifySmsOptOutCommunicationRecipientTransaction.cs:104-108` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Transactions/InteractionTransaction.cs:624-652` | `Initialize` | `#if` / `#else` | 2 |

### Rock/UniversalSearch/IndexComponents (2)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/UniversalSearch/IndexComponents/Lucene.cs:925-930` | `CreateIndex` | `#if` / `#else` | 1 |
| `Rock/UniversalSearch/IndexComponents/Lucene.cs:997-1002` | `IndexDocument` | `#if` / `#else` | 1 |

### Rock/Utility (4)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Utility/IdHasher.cs:50-64` | `IdHasher` | `#if` / `#else` | 1 |
| `Rock/Utility/Reflection.cs:1127-1135` | `GetPluginAssemblies` | `#if` / `#else` | 1 |
| `Rock/Utility/Reflection.cs:1165-1173` | `GetPluginAssemblies` | `#if` / `#else` | 3 |
| `Rock/Utility/RockDateTimeHelper.cs:141-169` | `UpdateSundayDateData` | `#if` / `#else` | 12 |

### Rock/Utility/ExtensionMethods (6)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Utility/ExtensionMethods/LavaExtensions.cs:585-607` | `GetDbContextFromEntity` | `#if` / `#else` | 6 |
| `Rock/Utility/ExtensionMethods/LavaExtensions.cs:713-717` | `ResolveMergeFieldsInternal` | `#if` / `#else` | 1 |
| `Rock/Utility/ExtensionMethods/LavaLibraryExtensions.cs:61-73` | `GetLavaDataObjectInfo` | `#if` / `#else` | 4 |
| `Rock/Utility/ExtensionMethods/LavaLibraryExtensions.cs:559-563` | `RenderLava` | `#if` / `#else` | 1 |
| `Rock/Utility/ExtensionMethods/LavaLibraryExtensions.cs:653-657` | `RenderLava` | `#if` / `#else` | 1 |
| `Rock/Utility/ExtensionMethods/StringRockExtensions.cs:38-42` | `XxHash` | `#if` / `#else` | 1 |

### Rock/Utility/Settings (2)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Utility/Settings/RockInstanceConfigurationService.cs:96-102` | `PhysicalDirectory` | `#if` / `#else` | 1 |
| `Rock/Utility/Settings/RockInstanceConfigurationService.cs:117-123` | `ApplicationDirectory` | `#if` / `#else` | 1 |

### Rock/Web (7)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Web/FileUploadException.cs:26-36` | `FileUploadException` | `#if` / `#else` | 3 |
| `Rock/Web/FileUploadException.cs:42-49` | `FileUploadException` | `#if` / `#else` | 3 |
| `Rock/Web/Fingerprint.cs:63-111` | `Tag` | `#if` / `#else` | 18 |
| `Rock/Web/PageReference.cs:148-154` | `_routeMatchers` | .NET only | 1 |
| `Rock/Web/PageReference.cs:287-333` | `PageReference` | `#if` / `#else` | 1 |
| `Rock/Web/PageReference.cs:341-453` | `SetPageFromUri` | .NET only | 65 |
| `Rock/Web/PageReference.cs:686-701` | `BuildRouteURL` | `#if` / `#else` | 1 |

### Rock/Web/Cache (8)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Web/Cache/Entities/CampusCache.cs:396-403` | `ContainsGeoPoint` | `#if` / `#else` | 4 |
| `Rock/Web/Cache/Entities/CampusCache.cs:413-417` | `ContainsGeoPoint` | `#if` / `#else` | 1 |
| `Rock/Web/Cache/Entities/CampusCache.cs:673-677` | `GeoFence` | `#if` / `#else` | 1 |
| `Rock/Web/Cache/Entities/CampusCache.cs:713-719` | `CampusLocation` | `#if` / `#else` | 2 |
| `Rock/Web/Cache/Entities/DataViewCache.cs:308-312` | `GetQuery` | `#if` / `#else` | 1 |
| `Rock/Web/Cache/Entities/SiteCache.cs:113-184` | `Theme` | `#if` / `#else` | 1 |
| `Rock/Web/Cache/Entities/SiteCache.cs:693-709` | `GetLoginUrlWithReturnUrl` | `#if` / `#else` | 1 |
| `Rock/Web/Cache/RockCacheManager.cs:98-125` | `GetCacheConfig` | `#if` / `#else` | 10 |

### Rock/Web/HttpModules (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Web/HttpModules/HttpModuleComponent.cs:26-30` | `HttpModuleComponent` | `#if` / `#else` | 1 |

### Rock/Web/Utilities (1)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Web/Utilities/RockUpdateHelper.cs:42-46` | `GetEnvDataAsJson` | `#if` / `#else` | 1 |

### Rock/WebFarm (2)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/WebFarm/RockWebFarm.cs:428-435` | `Shutdown` | `#if` / `#else` | 2 |
| `Rock/WebFarm/RockWebFarm.cs:1094-1098` | `Debug` | `#if` / `#else` | 1 |

### Rock/Workflow/Action (5)

| Location | Near member | Shape | .NET lines |
|---|---|---|---|
| `Rock/Workflow/Action/WorkflowAttributes/SetAttributeToCurrentPerson.cs:92-96` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Workflow/Action/WorkflowControl/ElectronicSignature.cs:371-375` | `CompleteDocumentSigning` | `#if` / `#else` | 1 |
| `Rock/Workflow/Action/WorkflowControl/PaymentEntry.cs:877-881` | `SaveTransaction` | `#if` / `#else` | 1 |
| `Rock/Workflow/Action/WorkflowControl/Redirect.cs:116-138` | `Execute` | `#if` / `#else` | 1 |
| `Rock/Workflow/Action/WorkflowControl/UserForm.cs:981-985` | `SetFormFieldValues` | `#if` / `#else` | 1 |

## Blocks with no .NET side

501 blocks with about 29,952 lines of .NET Framework code. A whole-file row means nothing in that file compiles for .NET.

| File | Blocks starting at line | .NET Framework lines |
|---|---|---|
| `Rock.AI.Agent.Tests/Skills/GroupSkill/GroupSkillTests.FindNearbyGroups.cs` | 150, 239 | 33 |
| `Rock.AI.Agent.Tests/Skills/NoteSkill/NoteSkillTests.DeleteNote.cs` | 36 | 15 |
| `Rock.AI.Agent.Tests/Skills/NoteSkill/NoteSkillTests.cs` | 102 | 10 |
| `Rock.Blocks/Administration/PageProperties.cs` | 1075 | 1 |
| `Rock.Blocks/Administration/SystemInformation.cs` | 316, 365, 416 | 65 |
| `Rock.Blocks/CheckIn/Manager/PersonRight.cs` | 736, 779 | 81 |
| `Rock.Blocks/CheckIn/RapidAttendanceEntry.cs` | 1517 | 1 |
| `Rock.Blocks/Cms/EmailForm.cs` | 370 | 16 |
| `Rock.Blocks/Cms/MediaElementDetail.cs` | 1211 | 39 |
| `Rock.Blocks/Cms/PageRouteDetail.cs` | 492 | 1 |
| `Rock.Blocks/Finance/ScheduledTransactionEditV2.cs` | 930, 1194 | 31 |
| `Rock.Blocks/Group/GroupAttendanceList.cs` | 692 | 4 |
| `Rock.Blocks/Group/GroupDetail.cs` | 1688 | 8 |
| `Rock.Blocks/Mobile/Connection/AddConnectionRequest.cs` | whole file | 662 |
| `Rock.Blocks/Mobile/Connection/ConnectionOpportunityList.cs` | whole file | 313 |
| `Rock.Blocks/Mobile/Connection/ConnectionRequestDetail.cs` | whole file | 2230 |
| `Rock.Blocks/Mobile/Connection/ConnectionRequestList.cs` | whole file | 335 |
| `Rock.Blocks/Mobile/Connection/ConnectionTypeList.cs` | whole file | 195 |
| `Rock.Blocks/Mobile/Connection/MyConnectionRequests.cs` | whole file | 177 |
| `Rock.Blocks/Mobile/MobileApplicationDetail.cs` | whole file | 1293 |
| `Rock.Blocks/Mobile/MobileDeepLinkDetail.cs` | whole file | 395 |
| `Rock.Blocks/Reporting/PageParameterFilter.cs` | 757, 774, 792 | 13 |
| `Rock.Blocks/Rsvp/RsvpDetail.cs` | 644 | 4 |
| `Rock.Blocks/Security/Login.cs` | whole file | 1721 |
| `Rock.Blocks/Workflow/WorkflowEntry.cs` | 1567, 2097 | 287 |
| `Rock.Rest/ApiControllerBase.cs` | 132, 142, 528 | 24 |
| `Rock.Rest/Filters/AuthenticateAttribute.cs` | 61, 106, 216 | 73 |
| `Rock.Rest/v2/BlockActionsController.cs` | 683 | 8 |
| `Rock.Rest/v2/ControlsController.cs` | 5131, 5371, 5562, 5572, 5821, 5862, 5942, 6011, 6908, 11520, 12518 | 24 |
| `Rock.Slingshot/BulkImport/BulkImportHelper.cs` | 970, 1055, 1772, 1831, 2436, 2497 | 15 |
| `Rock.Slingshot/SlingshotImport/SlingshotImporter.cs` | 490 | 1 |
| `Rock.Tests.Integration/Core/Field/Types/AddressFieldTypeTests.cs` | 31 | 54 |
| `Rock.Tests.Integration/Core/Field/Types/PhoneNumberFieldTypeTests.cs` | whole file | 62 |
| `Rock.Tests.Integration/Core/FieldTypesListing.cs` | whole file | 47 |
| `Rock.Tests.Integration/Core/Lava/Blocks/KioskTests.cs` | whole file | 46 |
| `Rock.Tests.Integration/Core/Lava/Filters/MiscellaneousFilterTests.cs` | 155 | 12 |
| `Rock.Tests.Integration/Core/Lava/Filters/WebFilterTests.cs` | 59, 161 | 26 |
| `Rock.Tests.Integration/Core/ListSourceGuardTests.cs` | 587 | 18 |
| `Rock.Tests.Integration/Core/Model/BinaryFileTests.cs` | 48, 87 | 108 |
| `Rock.Tests.Integration/Core/Model/DeviceTests.cs` | whole file | 82 |
| `Rock.Tests.Integration/Core/Model/InteractionServiceTests.cs` | 205 | 43 |
| `Rock.Tests.Integration/Finance/CheckScanner/CheckScannerRestTests.cs` | whole file | 258 |
| `Rock.Tests.Integration/Issues/Issues_v16.cs` | 92 | 19 |
| `Rock.Tests.Integration/Reporting/ReportBuilder/ReportBuilderTests.cs` | 45, 451 | 139 |
| `Rock.Tests.Integration/Rest/ControllersTests/AttendanceControllerTests.cs` | whole file | 64 |
| `Rock.Tests.Integration/Rest/ControllersTests/AuthControllerTests.cs` | whole file | 124 |
| `Rock.Tests.Integration/Rest/ControllersTests/FollowingControllerTests.cs` | whole file | 72 |
| `Rock.Tests.Integration/Rest/Filters/AuthenticateAttributeTests.cs` | whole file | 74 |
| `Rock.Tests.Integration/Rest/PeoplePostItemTests.cs` | whole file | 237 |
| `Rock.Tests.Integration/Security/RockSigningCredentialsTests.cs` | whole file | 168 |
| `Rock.Tests.Integration/Web/Controls/AddressControlTests.cs` | whole file | 70 |
| `Rock.Tests/Blocks/Mobile/Finance/GivingTests.cs` | whole file | 175 |
| `Rock.Tests/Blocks/Security/LoginTests.cs` | whole file | 364 |
| `Rock.Tests/Lava/Tags/StylesheetLessCompilerTests.cs` | whole file | 235 |
| `Rock.Tests/Model/ExceptionLogServiceRedactionTests.cs` | 199 | 26 |
| `Rock.Tests/Model/PersonSessionServiceTests.cs` | 563, 3758 | 349 |
| `Rock.Tests/Net/RockRequestContextTests.cs` | 912, 1262, 1477 | 175 |
| `Rock.Tests/Rest/IncludeRelatedRecordsAttributeTests.cs` | whole file | 140 |
| `Rock.Tests/Rest/NotClientWritableAttributeTests.cs` | 128 | 22 |
| `Rock.Tests/Rest/RockV2SchemaFilterTests.cs` | whole file | 118 |
| `Rock.Tests/Security/ExternalRedirectStateCookieTests.cs` | whole file | 122 |
| `Rock.Tests/Security/PersonTokenScopeTests.cs` | 193 | 40 |
| `Rock.Tests/Slingshot/PersonCsvMapperTest.cs` | whole file | 170 |
| `Rock.Tests/Slingshot/PersonPhoneCsvMapperTest.cs` | whole file | 76 |
| `Rock.Tests/Web/PageReferenceBreadCrumbTests.cs` | whole file | 186 |
| `Rock.Tests/Web/UI/RockPageRequestValidationTests.cs` | whole file | 35 |
| `Rock.Tests/Web/Utilities/RockUpdateHelperTests.cs` | 16 | 12 |
| `Rock.WebStartup/RockApplicationStartupHelper.cs` | 491, 554, 1632 | 18 |
| `Rock/Blocks/RockMobileBlockTypeCustomSettingsProvider.cs` | whole file | 11 |
| `Rock/Blocks/Types/Mobile/Finance/Giving.cs` | whole file | 1304 |
| `Rock/Blocks/Types/Mobile/Groups/GroupMemberList.cs` | 738 | 30 |
| `Rock/Bulk/SampleData/SampleDataManager.cs` | 376, 558 | 2 |
| `Rock/CheckIn/CheckinConfigurationHelper.cs` | 31 | 81 |
| `Rock/CheckIn/CheckinManagerHelper.cs` | 79, 180 | 143 |
| `Rock/CheckIn/v2/DefaultSaveProvider.cs` | 421 | 1 |
| `Rock/Cms/Utm/UtmHelper.cs` | 38, 70 | 25 |
| `Rock/Communication/Chat/Stream/StreamChatProvider.cs` | 3739 | 1 |
| `Rock/Communication/Chat/Stream/StreamIgnoreWebhooksHandler.cs` | 42 | 4 |
| `Rock/Communication/CommunicationTemplateHelper.cs` | 384 | 36 |
| `Rock/Communication/Medium/Email.cs` | 129 | 4 |
| `Rock/Communication/Medium/PushNotification.cs` | 46 | 7 |
| `Rock/Communication/Medium/Sms.cs` | 81 | 6 |
| `Rock/Communication/MediumComponent.cs` | 88 | 1 |
| `Rock/Communication/Transport/Twilio.cs` | 384 | 6 |
| `Rock/Communication/VideoEmbed/VideoEmbedComponent.cs` | 51 | 57 |
| `Rock/Configuration/HostingSettings.cs` | 65 | 1 |
| `Rock/Configuration/WebFormsInitializationSettings.cs` | whole file | 111 |
| `Rock/Constants/DisplayStrings.cs` | 116, 153 | 14 |
| `Rock/Data/BoundFieldTypeAttribute.cs` | 44 | 4 |
| `Rock/Data/DbContext.cs` | 233, 714 | 6 |
| `Rock/Data/DecimalPrecisionAttributeConvention.cs` | whole file | 12 |
| `Rock/Data/IRockStoreModelConvention.cs` | whole file | 9 |
| `Rock/Data/Interception/QueryHintDbCommandInterceptor.cs` | whole file | 64 |
| `Rock/Data/Interception/QueryHintScope.cs` | whole file | 23 |
| `Rock/Data/Interception/RockEfInterceptor.cs` | whole file | 130 |
| `Rock/Data/RockContext.cs` | 88, 305 | 12 |
| `Rock/Data/RockContextConfig.cs` | whole file | 15 |
| `Rock/Data/RockContextReadOnly.cs` | 82 | 11 |
| `Rock/Data/RockPluginDBInitializer.cs` | whole file | 12 |
| `Rock/Data/RouteAttribute.cs` | whole file | 25 |
| `Rock/Data/Service.cs` | 961 | 6 |
| `Rock/Data/Udf/DbMetadataExtensions.cs` | whole file | 50 |
| `Rock/Data/Udf/GetAddressStoreFunctionInjectionConvention.cs` | whole file | 31 |
| `Rock/Data/Udf/GetGeofencedGroupNamesStoreFunctionInjectionConvention.cs` | whole file | 27 |
| `Rock/Data/Udf/GetSpousePersonIdFromPersonIdStoreFunctionInjectionConvention.cs` | whole file | 23 |
| `Rock/Extension/Component.cs` | 209 | 3 |
| `Rock/Field/FieldType.cs` | 84, 124, 578, 770, 852, 891, 1014, 1271 | 276 |
| `Rock/Field/IFieldType.cs` | 88, 114, 371, 457, 483, 516, 562 | 15 |
| `Rock/Field/Types/ConditionalScaleFieldType.cs` | 666 | 44 |
| `Rock/Field/Types/MediaElementFieldType.cs` | 427 | 18 |
| `Rock/Field/Types/WorkflowActivityTypeFieldType.cs` | 164 | 5 |
| `Rock/Field/Types/WorkflowAttributeFieldType.cs` | 131 | 10 |
| `Rock/Field/Types/WorkflowTextOrAttributeFieldType.cs` | 87 | 10 |
| `Rock/Financial/IHostedGatewayComponent.cs` | whole file | 17 |
| `Rock/Financial/IWebhookGatewayComponent.cs` | whole file | 10 |
| `Rock/Financial/PaymentInfo.cs` | 240 | 9 |
| `Rock/Financial/TestGateway.cs` | 800, 956 | 213 |
| `Rock/Jobs/CollectHostingMetrics.cs` | 81 | 27 |
| `Rock/Jobs/ConnectionRequestWorkflowTriggers.cs` | 41, 79 | 2 |
| `Rock/Jobs/DataAutomation.cs` | 50, 101 | 2 |
| `Rock/Jobs/PostUpdateJobs/PostV141RecreateMetricAnalyticsViews.cs` | 62 | 4 |
| `Rock/Jobs/PostUpdateJobs/PostV141UpdateValueAsColumns.cs` | 176 | 4 |
| `Rock/Jobs/RockCleanup.cs` | 1913 | 5 |
| `Rock/Jobs/RockTriggerListener.cs` | 215 | 10 |
| `Rock/Lava/Blocks/JavascriptBlock.cs` | 118 | 14 |
| `Rock/Lava/Blocks/RockEntityBlock.cs` | 168, 251, 427, 533, 815 | 50 |
| `Rock/Lava/Blocks/RockEntityDeleteBlock.cs` | 106 | 1 |
| `Rock/Lava/Blocks/RockEntityModifyBlock.cs` | 110 | 1 |
| `Rock/Lava/Blocks/StylesheetBlock.cs` | 73, 94, 202 | 97 |
| `Rock/Lava/Blocks/StylesheetLessCompiler.cs` | whole file | 193 |
| `Rock/Lava/Filters/LavaFilters.cs` | 3491, 3516, 5812, 6231 | 75 |
| `Rock/Lava/Helpers/LavaPersonalizationHelper.cs` | 250 | 67 |
| `Rock/Lava/LavaHelper.cs` | 122, 145, 157, 218, 232, 570 | 60 |
| `Rock/Lava/LavaService.cs` | 481 | 15 |
| `Rock/Lava/Shortcodes/MediaPlayerShortcode.cs` | 566 | 4 |
| `Rock/Lava/Shortcodes/NetworkGraphShortcode.cs` | 317 | 7 |
| `Rock/Lava/WebsiteLavaFileSystem.cs` | 327 | 4 |
| `Rock/Lava/WebsiteLavaHost.cs` | 102 | 11 |
| `Rock/MergeTemplates/HtmlMergeTemplateType.cs` | 186, 198 | 9 |
| `Rock/MergeTemplates/WordDocumentMergeTemplateType.cs` | 72, 84 | 9 |
| `Rock/Model/CMS/BlockType/BlockTypeService.cs` | 168, 821 | 7 |
| `Rock/Model/CMS/Page/Page.SaveHook.cs` | 60 | 22 |
| `Rock/Model/CMS/PageRoute/PageRoute.SaveHook.cs` | 42 | 18 |
| `Rock/Model/CMS/PageRoute/PageRouteService.cs` | 59 | 1 |
| `Rock/Model/CMS/PersonalLink/PersonalLinkService.cs` | 438, 460, 486, 533 | 33 |
| `Rock/Model/CMS/Theme/ThemeService.cs` | 55 | 49 |
| `Rock/Model/CRM/Assessment/DiscService.cs` | 491 | 39 |
| `Rock/Model/Core/AttributeValue/AttributeValue.Logic.cs` | 313 | 4 |
| `Rock/Model/Core/BinaryFile/BinaryFile.SaveHook.cs` | 87 | 42 |
| `Rock/Model/Core/Device/Device.Logic.cs` | 47 | 1 |
| `Rock/Model/Core/EntityType/EntityTypeService.cs` | 184 | 18 |
| `Rock/Model/Core/ExceptionLog/ExceptionLogService.cs` | 544 | 35 |
| `Rock/Model/Core/PersonToken/PersonToken.WebForms.cs` | 79 | 26 |
| `Rock/Model/Finance/FinancialAccount/FinancialAccountService.cs` | 217 | 15 |
| `Rock/Model/Group/Group/Group.cs` | 979 | 1 |
| `Rock/Model/Group/GroupMember/GroupMember.cs` | 395 | 1 |
| `Rock/Model/Reporting/Report/Report.Logic.cs` | 65 | 5 |
| `Rock/Model/Security/History/HistoryLogin.Logic.cs` | 169 | 38 |
| `Rock/Model/Workflow/Workflow/Workflow.Logic.cs` | 234 | 1 |
| `Rock/Net/ClientInformation.cs` | 84 | 19 |
| `Rock/Net/RockRequestContext.cs` | 89, 366, 612, 728, 859, 2218 | 99 |
| `Rock/Personalization/PersonalizationRequestFilter.cs` | 26 | 1 |
| `Rock/Personalization/PersonalizationRequestFilters/BrowserRequestFilter.cs` | 63 | 4 |
| `Rock/Personalization/PersonalizationRequestFilters/CookieRequestFilter.cs` | 61 | 15 |
| `Rock/Personalization/PersonalizationRequestFilters/DeviceTypeRequestFilter.cs` | 49 | 9 |
| `Rock/Personalization/PersonalizationRequestFilters/EnvironmentRequestFilter.cs` | 59 | 4 |
| `Rock/Personalization/PersonalizationRequestFilters/GeolocationRequestFilter.cs` | 70 | 13 |
| `Rock/Personalization/PersonalizationRequestFilters/IPAddressRequestFilter.cs` | 59 | 12 |
| `Rock/Personalization/PersonalizationRequestFilters/PreviousActivityRequestFilter.cs` | 42 | 4 |
| `Rock/Personalization/PersonalizationRequestFilters/QueryStringRequestFilter.cs` | 61 | 4 |
| `Rock/Plugin/Migration.cs` | 123 | 171 |
| `Rock/Reporting/ComparisonHelper.cs` | 213, 258 | 71 |
| `Rock/Reporting/Dashboard/DashboardWidget.cs` | whole file | 107 |
| `Rock/Reporting/Dashboard/MetricChartDashboardWidget.cs` | whole file | 538 |
| `Rock/Reporting/DataFilter/BaseAccountFilter.cs` | 183 | 38 |
| `Rock/Reporting/DataFilter/BenevolenceRequest/TotalBenevolenceFilter.cs` | 169 | 50 |
| `Rock/Reporting/DataFilter/ConnectionRequest/ConnectionOpportunityFilter.cs` | 343 | 28 |
| `Rock/Reporting/DataFilter/ContentChannelItem/ContentChannel.cs` | 168 | 44 |
| `Rock/Reporting/DataFilter/ContentChannelItem/ContentChannelType.cs` | 167 | 42 |
| `Rock/Reporting/DataFilter/EntityFieldFilter.cs` | 37, 228 | 121 |
| `Rock/Reporting/DataFilter/FinancialTransaction/TotalAmountFilter.cs` | 165 | 50 |
| `Rock/Reporting/DataFilter/Group/ContainsGroupMembersFilter.cs` | 276, 377 | 75 |
| `Rock/Reporting/DataFilter/Group/ContainsPeopleFilter.cs` | 276, 377 | 75 |
| `Rock/Reporting/DataFilter/Group/DistanceFromFilter.cs` | 284 | 61 |
| `Rock/Reporting/DataFilter/Group/GroupAttributesFilter.cs` | 310 | 178 |
| `Rock/Reporting/DataFilter/Group/GroupBranchFilter.cs` | 227 | 31 |
| `Rock/Reporting/DataFilter/Group/GroupTypeFilter.cs` | 165 | 36 |
| `Rock/Reporting/DataFilter/Group/MemberCountFilter.cs` | 215 | 89 |
| `Rock/Reporting/DataFilter/Group/SignUpOpportunityHasNoAttendanceFilter.cs` | 197, 394 | 79 |
| `Rock/Reporting/DataFilter/Group/SignUpOpportunityHasNoMembersFilter.cs` | 205, 379 | 77 |
| `Rock/Reporting/DataFilter/GroupMembers/GroupMemberAttributesFilter.cs` | 398 | 174 |
| `Rock/Reporting/DataFilter/GroupMembers/GroupMemberGroupTypeFilter.cs` | 167 | 32 |
| `Rock/Reporting/DataFilter/IRelatedChildDataView.cs` | 23 | 1 |
| `Rock/Reporting/DataFilter/IUpdateSelectionFromPageParameters.cs` | 28 | 1 |
| `Rock/Reporting/DataFilter/OtherDataViewFilter.cs` | 202, 327, 402 | 82 |
| `Rock/Reporting/DataFilter/Person/AgeFilter.cs` | 188 | 63 |
| `Rock/Reporting/DataFilter/Person/AttendanceCampusFilter.cs` | 230 | 134 |
| `Rock/Reporting/DataFilter/Person/CommunicationStatusFilter.cs` | 193 | 47 |
| `Rock/Reporting/DataFilter/Person/DistanceFromFilter.cs` | 267 | 42 |
| `Rock/Reporting/DataFilter/Person/DocumentTypeFilter.cs` | 203 | 58 |
| `Rock/Reporting/DataFilter/Person/FinancialScheduledTransactionDataViewFilter.cs` | 108 | 38 |
| `Rock/Reporting/DataFilter/Person/FirstContributionDateFilter.cs` | 193 | 60 |
| `Rock/Reporting/DataFilter/Person/GivingAlertsFilter.cs` | 258 | 85 |
| `Rock/Reporting/DataFilter/Person/GradeFilter.cs` | 216 | 60 |
| `Rock/Reporting/DataFilter/Person/GroupAttendanceFilter.cs` | 213 | 134 |
| `Rock/Reporting/DataFilter/Person/GroupLocationScheduleFilter.cs` | 235 | 158 |
| `Rock/Reporting/DataFilter/Person/GroupMemberDataViewFilter.cs` | 281, 478 | 88 |
| `Rock/Reporting/DataFilter/Person/GroupTypeFirstAttendanceFilter.cs` | 195 | 120 |
| `Rock/Reporting/DataFilter/Person/HasCompletedCourseFilter.cs` | 188 | 151 |
| `Rock/Reporting/DataFilter/Person/HasDuplicateEmailFilter.cs` | 106 | 15 |
| `Rock/Reporting/DataFilter/Person/HasDuplicatePhoneFilter.cs` | 107 | 15 |
| `Rock/Reporting/DataFilter/Person/InGroupGeofenceFilter.cs` | 155 | 35 |
| `Rock/Reporting/DataFilter/Person/InteractionsFilter.cs` | 268 | 134 |
| `Rock/Reporting/DataFilter/Person/LocationDataViewFilter.cs` | 270, 420 | 60 |
| `Rock/Reporting/DataFilter/Person/LocationFilter.cs` | 345 | 62 |
| `Rock/Reporting/DataFilter/Person/PersonalDevicesFilter.cs` | 293 | 85 |
| `Rock/Reporting/DataFilter/Person/PostalCodeFilter.cs` | 205 | 65 |
| `Rock/Reporting/DataFilter/Person/PrimaryCampusFilter.cs` | 182 | 44 |
| `Rock/Reporting/DataFilter/Person/PrimaryCampusesFilter.cs` | 212 | 51 |
| `Rock/Reporting/DataFilter/Person/StepParticipantsByAttributeValueFilter.cs` | 343 | 219 |
| `Rock/Reporting/DataFilter/Person/WebsitePageViewFilter.cs` | 412 | 11 |
| `Rock/Reporting/DataFilter/PropertyFilter.cs` | 476 | 137 |
| `Rock/Reporting/DataFilter/Step/StepsAttributeValuesFilter.cs` | 343 | 219 |
| `Rock/Reporting/DataFilter/UserLogin/LoginTypeFilter.cs` | 302 | 13 |
| `Rock/Reporting/DataFilter/Workflow/WorkflowTypeFilter.cs` | 163 | 36 |
| `Rock/Reporting/DataSelect/BenevolenceRequest/TotalBenevolenceSelect.cs` | 80, 141 | 19 |
| `Rock/Reporting/DataSelect/FinancialTransaction/TotalAmountSelect.cs` | 80, 141 | 19 |
| `Rock/Reporting/DataSelect/FormattedFieldSelect.cs` | 252, 328, 422 | 101 |
| `Rock/Reporting/DataSelect/Group/DistanceFromSelect.cs` | 333 | 59 |
| `Rock/Reporting/DataSelect/Group/LocationSelect.cs` | 193 | 41 |
| `Rock/Reporting/DataSelect/Group/MemberCountSelect.cs` | 214 | 39 |
| `Rock/Reporting/DataSelect/Group/MemberListSelect.cs` | 142, 479 | 144 |
| `Rock/Reporting/DataSelect/Group/ParentGroupMemberListSelect.cs` | 127, 350 | 78 |
| `Rock/Reporting/DataSelect/Group/ParentGroupSelect.cs` | 130 | 7 |
| `Rock/Reporting/DataSelect/Group/ParticipationRateSelect.cs` | 291 | 49 |
| `Rock/Reporting/DataSelect/Group/ScheduleSelect.cs` | 141 | 6 |
| `Rock/Reporting/DataSelect/GroupMember/GroupAttributeSelect.cs` | 123, 224 | 74 |
| `Rock/Reporting/DataSelect/GroupMember/GroupCampus.cs` | 80 | 5 |
| `Rock/Reporting/DataSelect/GroupMember/GroupLinkSelect.cs` | 120 | 7 |
| `Rock/Reporting/DataSelect/GroupMember/PersonLinkSelect.cs` | 133 | 7 |
| `Rock/Reporting/DataSelect/LiquidSelect.cs` | 111, 213 | 47 |
| `Rock/Reporting/DataSelect/Person/AddressSelect.cs` | 250 | 78 |
| `Rock/Reporting/DataSelect/Person/AgeSelect.cs` | 163 | 15 |
| `Rock/Reporting/DataSelect/Person/CampusSelect.cs` | 151 | 15 |
| `Rock/Reporting/DataSelect/Person/ChildNamesSelect.cs` | 139, 388 | 103 |
| `Rock/Reporting/DataSelect/Person/CreatedNotesCountSelect.cs` | 253 | 51 |
| `Rock/Reporting/DataSelect/Person/DistanceFromSelect.cs` | 351 | 59 |
| `Rock/Reporting/DataSelect/Person/FamilyNameSelect.cs` | 151 | 15 |
| `Rock/Reporting/DataSelect/Person/FirstLastContributionSelect.cs` | 326 | 79 |
| `Rock/Reporting/DataSelect/Person/GradeSelect.cs` | 84, 163, 197 | 27 |
| `Rock/Reporting/DataSelect/Person/GroupParticipationSelect.cs` | 97, 381 | 89 |
| `Rock/Reporting/DataSelect/Person/HasCompletedCourseSelect.cs` | 181 | 101 |
| `Rock/Reporting/DataSelect/Person/HasCompletedProgramSelect.cs` | 126 | 41 |
| `Rock/Reporting/DataSelect/Person/InGroupGeofenceGroupTypeSelect.cs` | 183 | 28 |
| `Rock/Reporting/DataSelect/Person/InGroupGroupTypeSelect.cs` | 277 | 103 |
| `Rock/Reporting/DataSelect/Person/InteractionCountSelect.cs` | 306 | 135 |
| `Rock/Reporting/DataSelect/Person/InteractionDateSelect.cs` | 314 | 134 |
| `Rock/Reporting/DataSelect/Person/LastAttendedGroupOfType.cs` | 193 | 30 |
| `Rock/Reporting/DataSelect/Person/LastLoginSelect.cs` | 147 | 15 |
| `Rock/Reporting/DataSelect/Person/LastNoteSelect.cs` | 88, 245 | 53 |
| `Rock/Reporting/DataSelect/Person/ParentEmailSelect.cs` | 88, 244 | 42 |
| `Rock/Reporting/DataSelect/Person/ParentPhoneNumberSelect.cs` | 102, 240 | 44 |
| `Rock/Reporting/DataSelect/Person/ParentsNamesSelect.cs` | 103, 198 | 19 |
| `Rock/Reporting/DataSelect/Person/PersonLinkSelect.cs` | 169 | 7 |
| `Rock/Reporting/DataSelect/Person/PhoneNumberSelect.cs` | 235 | 90 |
| `Rock/Reporting/DataSelect/Person/PhotoSelect.cs` | 88, 228 | 52 |
| `Rock/Reporting/DataSelect/Person/RelatedPeopleSelect.cs` | 186, 515 | 84 |
| `Rock/Reporting/DataSelect/Person/SignalSelect.cs` | 83 | 6 |
| `Rock/Reporting/DataSelect/Person/TotalGivingAmountSelect.cs` | 202 | 148 |
| `Rock/Reporting/DataSelect/PrayerRequest/PersonLinkSelect.cs` | 139 | 7 |
| `Rock/Reporting/EntityHelper.cs` | 133, 286, 772 | 27 |
| `Rock/Reporting/ReportOutputBuilder.cs` | whole file | 923 |
| `Rock/Reporting/ReportingHelper.cs` | 43, 158, 632 | 708 |
| `Rock/Security/Authentication/ActiveDirectory.cs` | 106 | 12 |
| `Rock/Security/Authentication/Database.cs` | 152, 179 | 12 |
| `Rock/Security/Authentication/ExternalRedirect/ExternalRedirectStateCookie.cs` | 149 | 17 |
| `Rock/Security/Authentication/Facebook.cs` | 85, 135 | 25 |
| `Rock/Security/Authentication/Google.cs` | 80, 133, 162 | 25 |
| `Rock/Security/Authentication/OidcClient.cs` | 209, 254, 275, 789 | 31 |
| `Rock/Security/Authentication/PINAuthentication.cs` | 69, 96 | 12 |
| `Rock/Security/Authentication/PasswordlessAuthentication.cs` | 92, 112, 276 | 12 |
| `Rock/Security/Authentication/Twitter.cs` | 83, 142 | 31 |
| `Rock/Security/AuthenticationComponent.cs` | 97, 116 | 3 |
| `Rock/Security/Authorization.cs` | 892, 986, 1080 | 35 |
| `Rock/Storage/AssetStorage/AmazonS3Component.cs` | whole file | 671 |
| `Rock/Storage/AssetStorage/AssetStorageComponent.cs` | 61, 476, 635 | 69 |
| `Rock/Storage/AssetStorage/AzureCloudStorageComponent.cs` | 334, 609 | 5 |
| `Rock/Storage/AssetStorage/FileSystemComponent.cs` | 490, 518 | 6 |
| `Rock/Storage/AssetStorage/GoogleCloudStorageComponent.cs` | 403 | 4 |
| `Rock/Storage/Provider/GoogleCloudStorageProvider.cs` | 249 | 1 |
| `Rock/Storage/ProviderComponent.cs` | 104 | 8 |
| `Rock/Transactions/InteractionTransaction.cs` | 588, 661 | 38 |
| `Rock/Tv/TvHelper.cs` | 111 | 50 |
| `Rock/UniversalSearch/IndexModels/GroupIndex.cs` | 154 | 1 |
| `Rock/Utility/DebugHelper.cs` | 39 | 285 |
| `Rock/Utility/ExcelHelper.cs` | whole file | 275 |
| `Rock/Utility/ExpressionHelper.cs` | 599 | 13 |
| `Rock/Utility/ExtensionMethods/EntityExtensions.cs` | 37 | 8 |
| `Rock/Utility/ExtensionMethods/LavaExtensions.cs` | 76, 81 | 2 |
| `Rock/Utility/ExtensionMethods/LinqExtensions.cs` | 741 | 22 |
| `Rock/Utility/ExtensionMethods/LocationExtensions.cs` | 31 | 23 |
| `Rock/Utility/ExtensionMethods/Request.cs` | 31, 81, 427 | 50 |
| `Rock/Utility/ExtensionMethods/ScheduleExtensions.cs` | 51 | 12 |
| `Rock/Utility/FileUrlHelper.cs` | 86, 158 | 18 |
| `Rock/Utility/FileUtilities.cs` | 161, 236 | 110 |
| `Rock/Utility/IRockOwinStartup.cs` | whole file | 9 |
| `Rock/Utility/RockCacheability.cs` | 168 | 29 |
| `Rock/Utility/RockJsonMediaTypeFormatter.cs` | 32 | 261 |
| `Rock/Utility/TaskActivityMessageHub.cs` | whole file | 135 |
| `Rock/Utility/WebRequestHelper.cs` | 39, 225, 298, 447 | 179 |
| `Rock/Utility/ZebraPrint.cs` | 51, 316, 584, 608 | 253 |
| `Rock/Web/Cache/Entities/AttributeCache.cs` | 609 | 145 |
| `Rock/Web/Cache/Entities/BlockTypeCache.cs` | 289 | 12 |
| `Rock/Web/Cache/Entities/RequestFilterCache.cs` | 69 | 4 |
| `Rock/Web/Cache/Entities/SiteCache.cs` | 665, 683, 714, 732 | 87 |
| `Rock/Web/Cache/NonEntities/GlobalAttributesCache.cs` | 346, 476, 530, 584 | 61 |
| `Rock/Web/Cache/RockCache.cs` | 733 | 6 |
| `Rock/Web/FingerprintExpressionBuilder.cs` | whole file | 33 |
| `Rock/Web/HttpModule.cs` | whole file | 29 |
| `Rock/Web/HttpModules/DeepLinks.cs` | whole file | 192 |
| `Rock/Web/HttpModules/HttpModuleComponent.cs` | 37 | 1 |
| `Rock/Web/HttpModules/ResponseHeaders.cs` | whole file | 69 |
| `Rock/Web/HttpModules/RockGateway.cs` | whole file | 441 |
| `Rock/Web/HttpModules/SignalRErrorModule.cs` | whole file | 21 |
| `Rock/Web/InternalContext.cs` | whole file | 69 |
| `Rock/Web/PageReference.cs` | 80, 579, 995, 1288, 1320 | 174 |
| `Rock/Web/PageRouteWasUpdatedConsumer.cs` | 74 | 2 |
| `Rock/Web/RequestValidator.cs` | whole file | 30 |
| `Rock/Web/RockControlAdapter.cs` | whole file | 46 |
| `Rock/Web/RockCustomSettingsProvider.cs` | whole file | 78 |
| `Rock/Web/RockCustomSettingsUserControlProvider.cs` | whole file | 33 |
| `Rock/Web/RockPageHelper.cs` | 358 | 9 |
| `Rock/Web/RockRouteHandler.cs` | whole file | 468 |
| `Rock/Web/SystemSettings.cs` | 288 | 48 |
| `Rock/Web/UI/ICustomGridColumns.cs` | 115 | 10 |
| `Rock/Web/UI/RouteUtils.cs` | 33, 67 | 43 |
| `Rock/Web/Utilities/RockUpdateHelper.cs` | 52 | 1 |
| `Rock/Web/Utilities/WebDebugHelper.cs` | whole file | 67 |
| `Rock/WebFarm/RockWebFarm.cs` | 159, 176, 750, 775 | 43 |
| `Rock/Workflow/Action/Groups/PostAttendanceToGroup.cs` | 296 | 4 |
| `Rock/Workflow/Action/WorkflowControl/Redirect.cs` | 107, 158 | 15 |
| `Rock/Workflow/Action/WorkflowControl/ShowHtml.cs` | 77 | 32 |

<!-- generated:end -->

## Appendix: generator script

Save this as a file outside the repository and run it from the repository root. It needs Python 3 and Git, and replaces everything between the two `generated` comments:

```
python review_inventory.py origin/develop "Documentation/NetCore Conversion/review-inventory.md"
```

```python
"""Rewrites the generated part of review-inventory.md. Run it from the repository root.

Usage: python review_inventory.py <git ref> "Documentation/NetCore Conversion/review-inventory.md"
"""
import collections, re, subprocess, sys

REF, OUTPUT = sys.argv[1], sys.argv[2]
START, END = "<!-- generated:start -->", "<!-- generated:end -->"
CONDITIONAL = re.compile( r"^\s*#\s*(if|elif|else|endif)\b(.*)" )
MEMBER = re.compile( r"^(\s*)(?:\[[^\]]*\]\s*)*(?:(?:public|private|protected|internal|static|virtual|override|abstract|sealed|async|partial|readonly|new|extern|unsafe|const)\s+)+[^=;(]*?(\w+)\s*(?:<[^>(]*>)?\s*(?:\(|\{|=|;|$|:|where\b)" )
STUB_THROW = re.compile( r"throw new (?:System\.)?(?:NotImplemented|NotSupported)Exception" )
STUB_RETURN = re.compile( r"^return(?: (?:null|false|true|0|string\.Empty|\"\"|new (?:List|Dictionary)<[^>]*>\(\s*\)|default(?:\(.*\))?|Enumerable\.Empty<.*>\(\)|Array\.Empty<.*>\(\)))?;$" )
# Files whose NotSupported or NotImplemented throws are correct, so they are not stubs.
REAL_THROWS = { "Rock/Data/Internal/SqlBulkInsertHelper.cs", "Rock/Polyfills/EFSqlFunctions.cs" }
SYMBOLS = { "NET": ( 1, 0 ), "REVIEW_NET": ( 1, 0 ), "NETFRAMEWORK": ( 0, 1 ), "REVIEW_NETFRAMEWORK": ( 0, 1 ) }


def git( *args, data=None ):
    return subprocess.run( [ "git", *args ], input=data, capture_output=True, check=True ).stdout


def read_files():
    """Reads every C# file that has a REVIEW_ conditional at REF."""
    found = subprocess.run( [ "git", "grep", "-lzE", r"^\s*#\s*(el)?if.*REVIEW_", REF, "--", "*.cs" ], capture_output=True, check=True ).stdout
    names = [ n.split( ":", 1 )[1] for n in found.decode().split( "\0" ) if n ]
    raw = git( "cat-file", "--batch", data="".join( f"{REF}:{n}\n" for n in names ).encode() )
    at = 0
    for name in names:
        end = raw.index( b"\n", at )
        size = int( raw[at:end].split()[-1] )
        yield name, raw[end + 1:end + 1 + size].decode( "utf-8-sig", "replace" ).splitlines()
        at = end + 2 + size


def compile_rules():
    """The Compile items in the project files that change what the .NET build includes, in order."""
    rules = []
    projects = git( "ls-tree", "-r", "--name-only", REF ).decode().splitlines()
    for project in ( n for n in projects if n.endswith( ".csproj" ) ):
        folder = project.rpartition( "/" )[0]
        text = git( "show", f"{REF}:{project}" ).decode( "utf-8-sig" )
        if "net10.0" not in text:
            continue
        for group in re.findall( r"<ItemGroup(?![^>]*== 'net472')[^>]*>.*?</ItemGroup>", text, re.S ):
            for action, pattern in re.findall( r'<Compile (Remove|Include)="([^"]+)"', group ):
                pattern = re.escape( pattern.replace( "\\", "/" ) ).replace( r"\*\*/", "(.*/)?" ).replace( r"\*", "[^/]*" )
                rules.append( ( action == "Include", re.compile( f"{re.escape( folder )}/{pattern}$", re.I ) ) )
    return rules


def is_built( name, rules ):
    built = True
    for include, pattern in rules:
        if pattern.match( name ):
            built = include
    return built


def is_active( expression, platform ):
    expression = expression.split( "//" )[0]
    def value( match ):
        name = match.group( 0 )
        if name in SYMBOLS:
            return str( bool( SYMBOLS[name][platform] ) )
        if re.match( r"NET\d+_\d+_OR_GREATER", name ):
            return str( platform == 0 )
        return str( name == "DEBUG" )
    return eval( re.sub( r"[A-Za-z_]\w*", value, expression ).replace( "&&", " and " ).replace( "||", " or " ).replace( "!", " not " ).strip() )


def near_member( lines, start, end ):
    """The member that encloses the block, or the first member declared inside it."""
    body = [ l for l in lines[start + 1:end] if l.strip() and not l.strip().startswith( ( "#", "//", "/*", "*" ) ) ]
    if not body or body[0].startswith( "using " ):
        return ""
    indent = len( body[0] ) - len( body[0].lstrip() )
    for line in reversed( lines[:start] ):
        m = MEMBER.match( line )
        if m and len( m.group( 1 ) ) < indent:
            if re.search( r"\b(class|struct|interface|enum|record)\b", line ):
                break
            return m.group( 2 )
    for line in body:
        m = MEMBER.match( line )
        if m:
            t = re.search( r"\b(?:class|struct|interface|enum|record)\s+(\w+)", line )
            return t.group( 1 ) if t else m.group( 2 )
    # An attribute block belongs to the member that follows it.
    if body[0].strip().startswith( "[" ):
        for line in lines[end + 1:end + 25]:
            m = MEMBER.match( line )
            if m:
                t = re.search( r"\b(?:class|struct|interface|enum|record)\s+(\w+)", line )
                return t.group( 1 ) if t else m.group( 2 )
    return ""


def scan( name, lines ):
    stack, in_comment = [], False
    first_code = next( ( i for i, l in enumerate( lines ) if l.strip() and not l.strip().startswith( "//" ) ), 0 )
    for i, raw in enumerate( lines ):
        line = raw.strip()
        if in_comment:
            in_comment = "*/" not in line
            continue
        if line.startswith( "/*" ):
            in_comment = "*/" not in line
            continue
        m = CONDITIONAL.match( raw )
        if m:
            kind, expression = m.groups()
            if kind == "if":
                on = [ is_active( expression, 0 ), is_active( expression, 1 ) ]
                stack.append( dict( start=i, expression=expression.strip(), on=on, took=on[:], has_else=False, sides=( [], [] ) ) )
            elif kind == "elif":
                f = stack[-1]
                f["on"] = [ is_active( expression, p ) and not f["took"][p] for p in ( 0, 1 ) ]
                f["took"] = [ f["took"][p] or f["on"][p] for p in ( 0, 1 ) ]
                f["has_else"] = True
            elif kind == "else":
                f = stack[-1]
                f["on"], f["has_else"] = [ not t for t in f["took"] ], True
            else:
                f = stack.pop()
                if "REVIEW_" in f["expression"]:
                    rest = [ l for l in lines[i + 1:] if l.strip() ]
                    f.update( file=name, end=i, member=near_member( lines, f["start"], i ), whole=f["start"] <= first_code and not rest )
                    yield f
            continue
        if not line or line.startswith( ( "//", "#" ) ):
            continue
        for platform in ( 0, 1 ):
            if all( f["on"][platform] for f in stack ):
                for f in stack:
                    f["sides"][platform].append( line )


def classify( block ):
    net, framework = block["sides"]
    if not net and not block["has_else"]:
        if framework and all( l.startswith( "using " ) for l in framework ):
            return "using"
        if framework and all( l.startswith( "[" ) for l in framework ):
            return "attribute"
        return "missing"
    code = [ l for l in net if l not in "{};" ]
    if ( net or framework ) and all( l.startswith( "using " ) for l in net + framework ):
        return "using"
    if any( STUB_THROW.search( l ) for l in net ) and block["file"] not in REAL_THROWS:
        return "stub"
    statements = [ l for l in code if not MEMBER.match( l ) and not l.startswith( "[" ) ]
    if not code or ( len( statements ) == 1 and STUB_RETURN.match( statements[0] ) ) or ( not statements and "{" in net and "}" in net and len( code ) == 1 ):
        return "stub"
    return "converted"


def area( name ):
    return "/".join( name.split( "/" )[:-1][:3] )


def location( b ):
    return f"`{b['file']}` (whole file)" if b["whole"] else f"`{b['file']}:{b['start'] + 1}-{b['end'] + 1}`"


def code( text ):
    text = text if len( text ) <= 80 else text[:77] + "..."
    return "`" + text.replace( "|", "\\|" ) + "`"


def table( headings, rows ):
    yield "| " + " | ".join( headings ) + " |"
    yield "|" + "---|" * len( headings )
    for row in rows:
        yield "| " + " | ".join( str( c ) for c in row ) + " |"
    yield ""


def shape( b ):
    if not b["has_else"]:
        return ".NET only"
    return "`#if` / `#else`" if b["sides"][0] and b["sides"][1] else ".NET side only has code" if b["sides"][0] else "empty"


def render( blocks, skipped ):
    kinds = collections.defaultdict( list )
    for b in blocks:
        kinds[classify( b )].append( b )
    missing = kinds["missing"]
    commit = git( "log", "-1", "--format=%h, committed %cs", REF ).decode().strip()

    yield "## Counts"
    yield ""
    yield f"Generated from `{REF}` ({commit}). **{len( blocks ) + len( skipped )}** `REVIEW_` blocks in **{len( { b['file'] for b in blocks + skipped } )}** files."
    yield ""
    yield from table( ( "Kind", "Blocks", "Files", "What it means" ), [
        ( name, len( kinds[key] ), len( { b["file"] for b in kinds[key] } ), text ) for key, name, text in (
            ( "stub", "Stub", "The .NET side is empty, throws, or only returns a default value." ),
            ( "converted", "Converted", "The .NET side has code that nobody has signed off." ),
            ( "missing", "No .NET side", "The code only exists on .NET Framework." ),
            ( "using", "`using` only", "Only swaps `using` directives. Not listed below." ),
            ( "attribute", "Attribute only", "Only .NET Framework attributes. Not listed below." ) )
    ] + [ ( "Not built for .NET", len( skipped ), len( { b["file"] for b in skipped } ), "The project files leave the whole file out of the .NET build. Not listed below." ) ] )

    yield "## Summary by area"
    yield ""
    areas = sorted( { area( b["file"] ) for k in ( "stub", "converted", "missing" ) for b in kinds[k] } )
    yield from table( ( "Area", "Stubs", "Converted", "No .NET side" ), [
        ( f"`{a}`", *( sum( area( b["file"] ) == a for b in kinds[k] ) or "" for k in ( "stub", "converted", "missing" ) ) ) for a in areas ] )

    yield "## Stubs"
    yield ""
    yield from table( ( "Location", "Near member", ".NET side" ), [
        ( location( b ), code( b["member"] ) if b["member"] else "", code( next( ( l for l in b["sides"][0] if STUB_THROW.search( l ) ), None ) or next( ( l for l in b["sides"][0] if l.startswith( "return" ) ), "(empty)" ) ) ) for b in kinds["stub"] ] )

    yield "## Converted blocks by area"
    yield ""
    for a in sorted( { area( b["file"] ) for b in kinds["converted"] } ):
        rows = [ b for b in kinds["converted"] if area( b["file"] ) == a ]
        yield f"### {a} ({len( rows )})"
        yield ""
        yield from table( ( "Location", "Near member", "Shape", ".NET lines" ), [
            ( location( b ), code( b["member"] ) if b["member"] else "", shape( b ), len( b["sides"][0] ) ) for b in rows ] )

    yield "## Blocks with no .NET side"
    yield ""
    yield f"{len( missing )} blocks with about {sum( len( b['sides'][1] ) for b in missing ):,} lines of .NET Framework code. A whole-file row means nothing in that file compiles for .NET."
    yield ""
    files = collections.defaultdict( list )
    for b in missing:
        files[b["file"]].append( b )
    yield from table( ( "File", "Blocks starting at line", ".NET Framework lines" ), [
        ( f"`{f}`", "whole file" if any( b["whole"] for b in bs ) else ", ".join( str( b["start"] + 1 ) for b in bs ), sum( len( b["sides"][1] ) for b in bs ) ) for f, bs in sorted( files.items() ) ] )


def main():
    everything = [ b for name, lines in read_files() for b in scan( name, lines ) ]
    rules = compile_rules()
    skipped = [ b for b in everything if not is_built( b["file"], rules ) ]
    blocks = [ b for b in everything if is_built( b["file"], rules ) ]
    with open( OUTPUT, encoding="utf-8", newline="" ) as f:
        text = f.read()
    before, rest = text.split( START + "\n", 1 )
    after = rest.split( END + "\n", 1 )[1]
    body = "\n".join( render( blocks, skipped ) ).rstrip( "\n" )
    with open( OUTPUT, "w", encoding="utf-8", newline="" ) as f:
        f.write( f"{before}{START}\n\n{body}\n\n{END}\n{after}" )


main()
```
