// <copyright>
// Copyright by the Spark Development Network
//
// Licensed under the Rock Community License (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
// http://www.rockrms.com/license
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
// </copyright>
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data.Entity;
using System.Linq;

using Rock.Attribute;
using Rock.Cms.StructuredContent;
using Rock.Data;
using Rock.Enums.Lms;
using Rock.Lms;
using Rock.Model;
using Rock.Security;
using Rock.Utility;
using Rock.ViewModels.Blocks.Lms.LearningActivityComponent;
using Rock.ViewModels.Blocks.Lms.LearningClassActivityCompletionDetail;
using Rock.ViewModels.Blocks.Lms.LearningClassActivityDetail;
using Rock.ViewModels.Blocks.Lms.LearningClassAnnouncementDetail;
using Rock.ViewModels.Blocks.Lms.LearningClassContentPageDetail;
using Rock.ViewModels.Blocks.Lms.LearningClassDetail;
using Rock.ViewModels.Blocks.Lms.PublicLearningClassWorkspace;
using Rock.ViewModels.Utility;
using Rock.Web.UI.Controls;

using CommunicationType = Rock.Model.CommunicationType;

namespace Rock.Blocks.Lms
{
    /// <summary>
    /// The main block for interacting with enrolled classes.
    /// </summary>
    [DisplayName( "Public Learning Class Workspace" )]
    [Category( "LMS" )]
    [Description( "The main block for interacting with enrolled classes." )]
    [IconCssClass( "ti ti-question-mark" )]
    [SupportedSiteTypes( SiteType.Web )]

    #region Block Attributes

    [LinkedPage( "Facilitator Portal Page",
        Description = "The page that will be navigated to when clicking the facilitator portal link.",
        Key = AttributeKey.FacilitatorPortalPage,
        Order = 1 )]

    [CodeEditorField( "Lava Header Template",
        Key = AttributeKey.HeaderTemplate,
        Description = "The lava template to use to render the header on the page. Merge fields include: Course, Activities, Announcements, Facilitators, ContentPages and other Common Merge Fields. <span class='tip tip-lava'></span>",
        EditorMode = CodeEditorMode.Lava,
        EditorHeight = 400,
        IsRequired = false,
        DefaultValue = AttributeDefault.HeaderTemplate,
        Order = 2 )]

    [IntegerField( "Default Number of Notification/Announcement Items to Show",
        Key = AttributeKey.NumberOfNotificationsToShow,
        Description = "The default number of notifications and announcements to show on the class overview page.",
        IsRequired = true,
        DefaultIntegerValue = 5,
        Order = 3 )]

    [BooleanField(
        "Show Grades",
        Key = AttributeKey.ShowGrades,
        Description = "Determines if grades will be shown on the class overview page.",
        BooleanControlType = Rock.Enums.Controls.BooleanControlType.Toggle,
        IsRequired = true,
        DefaultBooleanValue = true,
        Order = 4 )]

    [BooleanField(
        "Enable Smart Scroll",
        Key = AttributeKey.EnableSmartScroll,
        Description = "Determines if the block should automatically scroll the main content section to the top whenever an activity is selected.",
        BooleanControlType = Rock.Enums.Controls.BooleanControlType.Toggle,
        IsRequired = false,
        DefaultBooleanValue = true,
        Order = 5 )]

    #endregion

    [Rock.SystemGuid.EntityTypeGuid( "1bf70976-85ac-43d3-b98a-0b87a2ffd9b6" )]
    [Rock.SystemGuid.BlockTypeGuid( "55f2e89b-de57-4e24-ac6c-576956fb97c5" )]
    public class PublicLearningClassWorkspace : RockBlockType
    {
        #region Keys

        private static class AttributeDefault
        {
            public const string HeaderTemplate = @"
<div class=""hero-section mb-5"">
    <div class=""hero-section-image"" style=""background-image: url('/GetImage.ashx?guid={{ Course.ImageBinaryFile.Guid }}')""></div>
    <div class=""hero-section-content"">
        <h1 class=""hero-section-title""> {{ Course.PublicName }} </h1>
        <p class=""hero-section-description""> {{ Course.Summary }} </p>
    </div>
</div>
";
        }

        private static class AttributeKey
        {
            public const string FacilitatorPortalPage = "FacilitatorPortalPage";
            public const string HeaderTemplate = "HeaderTemplate";
            public const string NumberOfNotificationsToShow = "NumberOfNotificationsToShow";
            public const string ShowGrades = "ShowGrades";
            public const string EnableSmartScroll = "EnableSmartScroll";
        }

        private static class PageParameterKey
        {
            public const string LearningClassId = "LearningClassId";
            public const string LearningCourseId = "LearningCourseId";
            public const string LearningProgramId = "LearningProgramId";
        }

        private static class NavigationUrlKey
        {
            public const string FacilitatorPortalPage = "FacilitatorPortalPage";
        }

        #endregion Keys

        #region Properties

        /// <summary>
        /// Determines whether the ShowGrades attribute is configured to show grades.
        /// </summary>
        /// <returns><c>true</c> if grades should be shown; otherwise <c>false</c></returns>
        bool AreGradesShown => GetAttributeValue( AttributeKey.ShowGrades ).AsBoolean();

        /// <summary>
        /// The Lava template to use for the header.
        /// </summary>
        string HeaderTemplate => GetAttributeValue( AttributeKey.HeaderTemplate ) ?? AttributeDefault.HeaderTemplate;

        /// <summary>
        /// The number of notifications to show.
        /// </summary>
        int NumberOfNotificationsToShow => GetAttributeValue( AttributeKey.NumberOfNotificationsToShow ).AsInteger();

        #endregion

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            GetHtmlContent( out var box );
            return box;
        }

        /// <inheritdoc/>
        protected override string GetInitialHtmlContent()
        {
            return GetHtmlContent( out var _ );
        }

        /// <summary>
        /// Gets the resolved Lava template for the block.
        /// </summary>
        /// <param name="box">The initialized <see cref="PublicLearningClassWorkspaceBox"/> for the block.</param>
        /// <returns>The resolved HeaderHTML for the block.</returns>
        private string GetHtmlContent( out PublicLearningClassWorkspaceBox box )
        {
            box = GetPublicLearningClassWorkspaceBox( out var course );

            var mergeFields = this.RequestContext.GetCommonMergeFields();
            mergeFields.Add( "Course", course );
            mergeFields.Add( "Activities", box.Activities );
            mergeFields.Add( "Announcements", box.Announcements );
            mergeFields.Add( "ContentPages", box.ContentPages );
            mergeFields.Add( "Facilitators", box.Facilitators );

            box.HeaderHtml = HeaderTemplate.ResolveMergeFields( mergeFields );
            return box.HeaderHtml;
        }

        /// <summary>
        /// Gets a list of student completion bag records for the student and class.
        /// </summary>
        /// <param name="currentPerson">The person the activities belong to.</param>
        /// <param name="classId">The identifier of the <see cref="LearningClass"/> for which to get activities.</param>
        /// <param name="includeComponentConfiguration">Whether to build the content of available activities; pass false when only availability is needed.</param>
        /// <returns>A <see cref="List{LearningClassActivityCompletionBag}"/> for the student and class.</returns>
        private List<LearningClassActivityCompletionBag> GetStudentActivities( Person currentPerson, int classId, bool includeComponentConfiguration = true )
        {
            var studentActivities = new List<LearningClassActivityCompletionBag>();

            var learningParticipantService = new LearningParticipantService( RockContext );

            var bags = learningParticipantService
                .GetParticipantBags( classId, false, currentPerson.Id );

            // Defer the current person participantData bag to the student one (if multiple present).
            // If they are also a facilitator we'll want to use the studentId for getting activities.
            var currentPersonParticipantBag = bags.OrderBy( p => p.IsFacilitator ).FirstOrDefault();

            // If the current person is a facilitator ensure
            // they have the access necessary for the instructor portal.
            currentPersonParticipantBag.IsFacilitator = bags.Any( p => p.IsFacilitator );

            var scales = new LearningClassService( RockContext )
                .GetClassScales( classId )
                .ToList()
                .OrderByDescending( s => s.ThresholdPercentage );

            var now = RockDateTime.Now;

            var activityCompletionService = new LearningClassActivityCompletionService( RockContext );

            var activities = learningParticipantService
                .GetStudentLearningPlan( classId, currentPerson.Id );

            // Get the necessary properties for all the binary files at once.
            var binaryFileIds = activities.Where( a => a.BinaryFileId.HasValue && a.BinaryFileId > 0 ).Select( a => a.BinaryFileId.Value ).ToList();
            var binaryFiles = new BinaryFileService( RockContext ).GetByIds( binaryFileIds ).Select( b => new
            {
                b.Id,
                b.FileName,
                b.Guid
            } );

            // Get all the components once rather than loading each one inside the foreach loop.
            var components = LearningActivityContainer.Instance.Components.Values.ToList();

            // For any graded activities get the PersonAlias for all graders.
            var personAliasIds = activities.Where( a => a.GradedByPersonAliasId.HasValue && a.GradedByPersonAliasId > 0 )
                .Select( a => ( int ) a.GradedByPersonAliasId )
                .Distinct()
                .ToList();
            var personAliases = new PersonAliasService( RockContext ).GetByIds( personAliasIds );

            // We need to track the previous completion for activities that become available upon completion of the previous.
            LearningClassActivityCompletionBag previousActivityCompletion = null;

            foreach ( var activity in activities )
            {
                var activityComponent = components.FirstOrDefault( c => c.Value.EntityType.Id == activity.LearningClassActivity.LearningActivity.ActivityComponentId ).Value;
                var componentData = activity.LearningClassActivity.LearningActivity.ActivityComponentSettingsJson.FromJsonOrNull<Dictionary<string, string>>()
                    ?? new Dictionary<string, string>();

                var isPreviousMethodCalculation = activity.LearningClassActivity.AvailabilityCriteria == AvailabilityCriteria.AfterPreviousCompleted;
                var isPreviousActivityCompleted = previousActivityCompletion == null || previousActivityCompletion.IsStudentCompleted | previousActivityCompletion.IsFacilitatorCompleted;

                // If the student has already completed it (and the available date was later changed)
                // or it's always available
                // or it's available date is passed.
                // or the previous activity is completed AND
                //    this activity is configured to become available after the previous activity is completed.
                var isActivityAvailable =
                    activity.IsStudentCompleted ||
                    activity.LearningClassActivity.AvailabilityCriteria == AvailabilityCriteria.AlwaysAvailable ||
                    ( activity.AvailableDateTime.HasValue && activity.AvailableDateTime.Value <= now ) ||
                    ( isPreviousMethodCalculation && isPreviousActivityCompleted );

                // The activity content (lesson text, questions) is only sent once the activity is available.
                var activityComponentBag = new LearningActivityComponentBag
                {
                    Name = activityComponent?.Name,
                    ComponentUrl = activityComponent?.ComponentUrl,
                    ComponentConfiguration = isActivityAvailable && includeComponentConfiguration
                        ? GetComponentConfiguration( activity.LearningClassActivity, activityComponent )
                        : new Dictionary<string, string>(),
                    HighlightColor = activityComponent?.HighlightColor,
                    IconCssClass = activityComponent?.IconCssClass,
                    IdKey = activityComponent?.EntityType.IdKey,
                    Guid = activityComponent?.EntityType.Guid.ToString()
                };

                var binaryFile = !activity.BinaryFileId.HasValue ?
                    null :
                    binaryFiles
                        .Where( b => b.Id == activity.BinaryFileId )
                        .Select( b => new ListItemBag { Text = b.FileName, Value = b.Guid.ToString() } )
                        .FirstOrDefault();

                // AvailableDateTime should have been calculated for the student
                // in the call to LearningParticipantService.GetStudentLearningPlan().
                var activityBag = new LearningClassActivityBag
                {
                    ActivityComponent = activityComponentBag,
                    AssignTo = activity.LearningClassActivity.AssignTo,
                    AvailableDateCalculated = activity.AvailableDateTime,
                    AvailabilityCriteria = activity.LearningClassActivity.AvailabilityCriteria,
                    AvailableDateDefault = activity.LearningClassActivity.AvailableDateDefault,
                    AvailableDateOffset = activity.LearningClassActivity.AvailableDateOffset,
                    CurrentPerson = currentPersonParticipantBag,
                    Description = activity.LearningClassActivity.LearningActivity.Description,
                    DueDateCalculated = activity.LearningClassActivity.DueDateCalculated,
                    DueDateCriteria = activity.LearningClassActivity.DueDateCriteria,
                    DueDateDefault = activity.LearningClassActivity.DueDateDefault,
                    DueDateDescription = activity.LearningClassActivity.DueDateDescription,
                    DueDateOffset = activity.LearningClassActivity.DueDateOffset,
                    IdKey = activity.IdKey,
                    IsStudentCommentingEnabled = activity.LearningClassActivity.IsStudentCommentingEnabled,
                    Name = activity.LearningClassActivity.Name,
                    Order = activity.LearningClassActivity.Order,
                    Points = activity.LearningClassActivity.Points,
                    SendNotificationCommunication = activity.LearningClassActivity.SendNotificationCommunication
                };

                var availableDate =
                    isPreviousMethodCalculation && isPreviousActivityCompleted ?
                    previousActivityCompletion?.CompletedDate :
                    activity.AvailableDateTime?.ToRockDateTimeOffset();

                var grade = activity.GetGrade( scales );
                var hasPassingGrade = grade?.IsPassing ?? false;

                var completionData = activity.ActivityComponentCompletionJson.FromJsonOrNull<Dictionary<string, string>>()
                    ?? new Dictionary<string, string>();

                var activityCompletion = new LearningClassActivityCompletionBag
                {
                    IdKey = activity.IdKey,
                    ClassActivityBag = activityBag,
                    CompletionValues = activityComponent.GetCompletionValues( activity, completionData, componentData, PresentedFor.Student, RockContext, RequestContext ),
                    AvailableDate = availableDate,
                    BinaryFile = binaryFile,
                    CompletedDate = activity.CompletedDateTime?.ToRockDateTimeOffset(),
                    DueDate = activity.DueDate?.ToRockDateTimeOffset(),
                    IsDueSoon = activity.DueDate.HasValue && activity.DueDate.Value >= RockDateTime.Now && activity.DueDate.Value <= RockDateTime.Now.AddDays( 7 ),
                    FacilitatorComment = activity.FacilitatorComment,
                    GradedByPersonAlias = activity.GradedByPersonAlias.ToListItemBag(),
                    GradeColor = grade?.HighlightColor,
                    GradeName = grade?.Name,
                    GradeText = activity.GetGradeText( scales ),
                    IsAvailable = isActivityAvailable,
                    IsGradePassing = activity.LearningClassActivity.Points == 0 || hasPassingGrade,
                    IsFacilitatorCompleted = activity.IsFacilitatorCompleted,
                    IsLate = activity.IsLate,
                    IsStudentCompleted = activity.IsStudentCompleted,
                    IsCompleted = activity.IsCompleted,
                    LearningClassActivityIdKey = activity.LearningClassActivity.IdKey,
                    PointsEarned = activity.PointsEarned,
                    RequiresScoring = activity.RequiresGrading,
                    Student = currentPersonParticipantBag,
                    StudentComment = activity.StudentComment,
                    WasCompletedOnTime = activity.WasCompletedOnTime
                };

                studentActivities.Add( activityCompletion );

                previousActivityCompletion = activityCompletion;
            }

            return studentActivities;
        }

        /// <summary>
        /// Gets the activity configuration (the content shown to the student) for the class activity.
        /// </summary>
        /// <param name="classActivity">The <see cref="LearningClassActivity"/> to get the configuration for.</param>
        /// <param name="activityComponent">The activity component used by the <paramref name="classActivity"/>.</param>
        /// <returns>The component configuration as presented to a student.</returns>
        private Dictionary<string, string> GetComponentConfiguration( LearningClassActivity classActivity, LearningActivityComponent activityComponent )
        {
            var componentData = classActivity.LearningActivity.ActivityComponentSettingsJson.FromJsonOrNull<Dictionary<string, string>>()
                ?? new Dictionary<string, string>();

            return activityComponent.GetActivityConfiguration( classActivity, componentData, PresentedFor.Student, RockContext, RequestContext );
        }

        /// <summary>
        /// Determines whether the person is a participant (student or facilitator) in the class.
        /// </summary>
        /// <param name="person">The person to check.</param>
        /// <param name="classId">The identifier of the <see cref="LearningClass"/>.</param>
        /// <returns><c>true</c> if the person is enrolled in the class; otherwise <c>false</c>.</returns>
        private bool IsPersonEnrolled( Person person, int classId )
        {
            return new LearningParticipantService( RockContext )
                .GetParticipants( classId )
                .Any( s => s.PersonId == person.Id );
        }

        /// <summary>
        /// Determines whether the person has lost access to the class, so none of its content may be shown to them.
        /// They lose access once they completed the class before today and historical access does not apply, either
        /// because the course does not allow it or because the semester is over.
        /// </summary>
        /// <param name="person">The person to check.</param>
        /// <param name="classId">The identifier of the <see cref="LearningClass"/>.</param>
        /// <returns><c>true</c> if the person has lost access to the class; otherwise <c>false</c>.</returns>
        private bool HasPersonLostClassAccess( Person person, int classId )
        {
            // Prefer the student record when the person is also a facilitator.
            var participant = new LearningParticipantService( RockContext ).Queryable()
                .Where( p => p.LearningClassId == classId && p.PersonId == person.Id )
                .OrderBy( p => p.GroupRole.IsLeader )
                .Select( p => new
                {
                    p.LearningCompletionDateTime,
                    p.LearningClass.LearningCourse.AllowHistoricalAccess,
                    SemesterEndDate = p.LearningClass.LearningSemester.EndDate
                } )
                .FirstOrDefault();

            if ( participant == null || !participant.LearningCompletionDateTime.HasValue )
            {
                return false;
            }

            var canShowHistoricalAccess = participant.AllowHistoricalAccess
                && ( !participant.SemesterEndDate.HasValue || participant.SemesterEndDate.Value.IsFuture() );

            return !canShowHistoricalAccess && !participant.LearningCompletionDateTime.Value.IsToday();
        }

        /// <summary>
        /// Gets a populated <see cref="PublicLearningClassWorkspaceBox"/> for the block.
        /// </summary>
        /// <param name="course">The Course with it's details.</param>
        /// <returns>A <see cref="PublicLearningClassWorkspaceBox"/>.</returns>
        private PublicLearningClassWorkspaceBox GetPublicLearningClassWorkspaceBox( out LearningCourse course )
        {
            var classIdKey = PageParameter( PageParameterKey.LearningClassId );
            var classId = new LearningClassService( RockContext ).GetSelect( classIdKey, c => c.Id, !PageCache.Layout.Site.DisablePredictableIds );

            if ( classId == 0 )
            {
                course = null;
                return new PublicLearningClassWorkspaceBox { ErrorMessage = $"The {LearningClass.FriendlyTypeName} was not found." };
            }

            var currentPerson = GetCurrentPerson();

            if ( currentPerson == null )
            {
                course = null;
                return new PublicLearningClassWorkspaceBox { ErrorMessage = "You must be logged in to view the class workspace." };
            }

            // Facilitators are also considered enrolled.
            if ( !IsPersonEnrolled( currentPerson, classId ) )
            {
                course = null;
                return new PublicLearningClassWorkspaceBox { ErrorMessage = "You must be enrolled to view the class workspace." };
            }

            // The course always comes from the class, so only the course of a class the person is in is shown.
            course = new LearningCourseService( RockContext ).Queryable()
                .AsNoTracking()
                .Include( c => c.ImageBinaryFile )
                .Include( c => c.LearningProgram )
                .FirstOrDefault( c => c.LearningClasses.Any( lc => lc.Id == classId ) );

            if ( course == null || course.PublicName.IsNullOrWhiteSpace() )
            {
                course = null;
                return new PublicLearningClassWorkspaceBox { ErrorMessage = $"The {LearningCourse.FriendlyTypeName} was not found." };
            }

            var box = new PublicLearningClassWorkspaceBox
            {
                ClassIdKey = classIdKey,
                CourseIdKey = course.IdKey,
                CourseImageGuid = course.ImageBinaryFile?.Guid,
                CourseName = course.PublicName,
                CourseSummary = course.Summary,
                ProgramConfigurationMode = course.LearningProgram.ConfigurationMode,
                NumberOfNotificationsToShow = NumberOfNotificationsToShow,
                ShowGrades = AreGradesShown,
                EnableSmartScroll = GetAttributeValue( AttributeKey.EnableSmartScroll ).AsBoolean()
            };

            var mergeFields = RequestContext.GetCommonMergeFields();
            var participantService = new LearningParticipantService( RockContext );

            box.EnableAnnouncements = course.EnableAnnouncements;

            var now = RockDateTime.Now;

            /*
                12/16/26 - JMH

                Content pages are written by LMS staff,
                so they render with no Lava commands and with person tokens turned off.
                The scope has to cover the final ToList() because that is when the content renders.

                Reason: LMS staff are not trusted Lava authors.
            */
            using ( PersonTokenScope.RestrictTo( null ) )
            {
                box.ContentPages = new LearningClassContentPageService( RockContext ).Queryable()
                    .Where( c => c.LearningClassId == classId && ( !c.StartDateTime.HasValue || c.StartDateTime <= now ) )
                    .Select( c => new
                    {
                        c.Id,
                        c.LearningClassId,
                        c.Title,
                        c.StartDateTime,
                        c.Content
                    } )
                    .ToList()
                    .Select( c => new LearningClassContentPageBag
                    {
                        Content = new StructuredContentHelper( c.Content )
                            .Render()
                            .ResolveMergeFields( mergeFields, new List<string>() ),
                        IdKey = IdHasher.Instance.GetHash( c.Id ),
                        LearningClassId = c.LearningClassId,
                        StartDateTime = c.StartDateTime,
                        Title = c.Title
                    } )
                    .ToList();
            }

            box.NavigationUrls = GetBoxNavigationUrls();

            box.Activities = GetStudentActivities( currentPerson, classId );
            box.Facilitators = participantService.GetFacilitatorBags( classId )
                .ToList()
                .Select( f => new LearningClassFacilitatorBag
                {
                    FacilitatorPersonId = f.PersonId,
                    FacilitatorEmail = f.Email,
                    FacilitatorName = f.Name,
                    FacilitatorRole = f.RoleName,
                    Facilitator = new ListItemBag
                    {
                        Value = f.Guid.ToString(),
                        Text = f.Name
                    }
                } )
                .ToList();

            var currentPersonGuid = currentPerson.Guid.ToString();

            box.IsCurrentPersonFacilitator = box.Activities.Any( a => a.ClassActivityBag.CurrentPerson.IsFacilitator );

            box.ShowCommunicationPreference = box.Activities.Any( a => a.ClassActivityBag.SendNotificationCommunication );

            // Prefer the student record when the person is also a facilitator.
            var participantData = participantService.Queryable()
                .Where( p => p.LearningClassId == classId && p.PersonId == currentPerson.Id )
                .OrderBy( p => p.GroupRole.IsLeader )
                .Select( p => new
                {
                    p.LearningGradingSystemScale,
                    p.LearningCompletionDateTime,
                    p.CommunicationPreference
                } )
                .FirstOrDefault();

            box.ClassCompletionDate = participantData?.LearningCompletionDateTime;

            if ( participantData != null && ( participantData.CommunicationPreference == CommunicationType.Email || participantData.CommunicationPreference == CommunicationType.SMS ) )
            {
                box.CommunicationPreference = ( Rock.Enums.Communication.CommunicationType ) participantData.CommunicationPreference;
            }
            else
            {
                box.CommunicationPreference = ( Rock.Enums.Communication.CommunicationType ) currentPerson.CommunicationPreference;
            }

            if ( HasPersonLostClassAccess( currentPerson, classId ) )
            {
                box.ErrorMessage = "This class has ended and is no longer available for viewing.";

                // Send no class content, but keep empty lists so the header Lava still resolves.
                box.Activities = new List<LearningClassActivityCompletionBag>();
                box.ContentPages = new List<LearningClassContentPageBag>();
                box.Announcements = new List<LearningClassAnnouncementBag>();
                box.Facilitators = new List<LearningClassFacilitatorBag>();
                box.Notifications = new List<PublicLearningClassWorkspaceNotificationBag>();
                box.CurrentGrade = null;
                box.ClassCompletionDate = null;

                return box;
            }

            if ( box.ShowGrades && participantData?.LearningGradingSystemScale != null )
            {
                box.CurrentGrade = new ViewModels.Blocks.Lms.LearningGradingSystemScaleDetail.LearningGradingSystemScaleBag
                {
                    Name = participantData.LearningGradingSystemScale.Name,
                    IsPassing = participantData.LearningGradingSystemScale.IsPassing,
                    Description = participantData.LearningGradingSystemScale.Description
                };
            }

            /*
                12/16/26 - JMH

                Announcements are written by LMS staff,
                so they render with no Lava commands and with person tokens turned off.
                The scope has to cover the final ToList() because that is when the description renders.

                Reason: LMS staff are not trusted Lava authors.
            */
            using ( PersonTokenScope.RestrictTo( null ) )
            {
                box.Announcements = new LearningClassAnnouncementService( RockContext ).GetForClass( classId ).ToList()
                    .Select( a => new LearningClassAnnouncementBag
                    {
                        CommunicationMode = a.CommunicationMode,
                        CommunicationSent = a.CommunicationSent,
                        Description = new StructuredContentHelper( a.Description )
                            .Render()
                            .ResolveMergeFields( mergeFields, new List<string>() ),
                        PublishDateTime = a.PublishDateTime,
                        Title = a.Title
                    } )
                    .OrderByDescending( a => a.PublishDateTime )
                    .ToList();
            }

            SetNotifications( box );

            return box;
        }

        /// <summary>
        /// Gets the box navigation URLs required for the page to operate.
        /// </summary>
        /// <returns>A dictionary of key names and URL values.</returns>
        private Dictionary<string, string> GetBoxNavigationUrls()
        {
            var queryParams = new Dictionary<string, string>
            {
                [PageParameterKey.LearningProgramId] = PageParameter( PageParameterKey.LearningProgramId ),
                [PageParameterKey.LearningCourseId] = PageParameter( PageParameterKey.LearningCourseId ),
                [PageParameterKey.LearningClassId] = PageParameter( PageParameterKey.LearningClassId )
            };

            return new Dictionary<string, string>
            {
                [NavigationUrlKey.FacilitatorPortalPage] = this.GetLinkedPageUrl( AttributeKey.FacilitatorPortalPage, queryParams )
            };
        }

        /// <summary>
        /// Sets the notifications on the box based on the box.Activities.
        /// </summary>
        /// <param name="box">The box to set the Notifications property on.</param>
        private void SetNotifications( PublicLearningClassWorkspaceBox box )
        {
            // Get the available activities that the student or facilitator haven't yet completed.
            box.Notifications = box.Activities
                .Where( a => ( a.IsAvailable && !a.IsStudentCompleted && !a.IsFacilitatorCompleted ) )
                .Select( a => new PublicLearningClassWorkspaceNotificationBag
                {
                    Content = a.IsDueSoon || a.IsLate ? $"Due {a.DueDate?.DateTime.ToElapsedString()}" : a.AvailableDate.HasValue ? $"Available {a.AvailableDate?.DateTime.ToElapsedString()}" : "Available",
                    LabelText = a.IsDueSoon ? "Due Soon" : a.IsLate ? "Late" : "Available",
                    LabelType = a.IsDueSoon ? "warning" : a.IsLate ? "danger" : "success",
                    NotificationDateTime = a.IsDueSoon || a.IsLate ? a.DueDate : a.AvailableDate,
                    Title = a.ClassActivityBag.Name
                } )
                .ToList();

            var nextAvailableActivity = box.Activities.OrderBy( a => a.AvailableDate )
                    .FirstOrDefault( a => !a.IsStudentCompleted && !a.IsFacilitatorCompleted && !a.IsAvailable );

            // If there's no available activities that the student hasn't completed.
            // Then show them their next available activity.
            if ( !box.Notifications.Any() && nextAvailableActivity != null )
            {
                box.Notifications.Add( new PublicLearningClassWorkspaceNotificationBag
                {
                    Content = nextAvailableActivity.ClassActivityBag.Description,
                    LabelText = "Available Soon",
                    LabelType = "default",
                    NotificationDateTime = nextAvailableActivity.AvailableDate,
                    Title = nextAvailableActivity.ClassActivityBag.Name
                } );
            }

            // Get any activities that have facilitator comments.
            var activityNotifications = box.Activities
                .Where( a => a.FacilitatorComment.IsNotNullOrWhiteSpace() )
                .Select( a => new PublicLearningClassWorkspaceNotificationBag
                {
                    Content = $"A facilitator commented on {a.ClassActivityBag.ActivityComponent.Name}: {a.ClassActivityBag.Name}.",
                    LabelText = "Comment",
                    LabelType = "default",
                    // We can no longer rely on the completed date time being the timestamp the facilitator added a
                    // comment, since we no longer set this timestamp value for student-assigned activites when a
                    // facilitator edits/grades the activity. This timestamp was previously only display in a tooltip
                    // (when hovering over the comment), so it's better to not display the tooltip than to display
                    // inaccurate information.
                    // https://github.com/SparkDevNetwork/Rock/issues/6710
                    //NotificationDateTime = a.CompletedDate,
                    Title = "Facilitator Comment"
                } )
                .ToList();

            box.Notifications.AddRange( activityNotifications.OrderBy( a => a.NotificationDateTime ?? DateTimeOffset.MaxValue ).ToList() );
        }

        #endregion

        #region Block Actions

        /// <summary>
        /// Performs the student completion logic for an activity.
        /// </summary>
        /// <param name="activityCompletionBag">The <see cref="LearningClassActivityCompletionBag" /> for the student.</param>
        /// <returns>The <see cref="LearningClassActivityCompletionBag" /> with any updates applied.</returns>
        [BlockAction]
        public BlockActionResult CompleteActivity( LearningClassActivityCompletionBag activityCompletionBag )
        {
            var completionId = IdHasher.Instance.GetId( activityCompletionBag.IdKey ).ToIntSafe();
            var classActivityId = IdHasher.Instance.GetId( activityCompletionBag.LearningClassActivityIdKey ).ToIntSafe();
            var classId = RequestContext.PageParameterAsId( PageParameterKey.LearningClassId );
            var currentPerson = GetCurrentPerson();

            if ( currentPerson == null )
            {
                // Shouldn't be possible.
                return ActionBadRequest( $"You must be logged in to complete activities." );
            }

            var activityCompletionService = new LearningClassActivityCompletionService( RockContext );
            var participantService = new LearningParticipantService( RockContext );

            var isStudent = participantService.Queryable()
                .Any( p =>
                    p.PersonId == currentPerson.Id
                    && p.LearningClassId == classId
                    && !p.GroupRole.IsLeader );

            if ( !isStudent )
            {
                return ActionBadRequest( $"Only active students may complete activities." );
            }

            if ( HasPersonLostClassAccess( currentPerson, classId ) )
            {
                return ActionBadRequest( "This class has ended and is no longer available for viewing." );
            }

            // Verify that the current person is the student for this activity completion.
            var completion = completionId == 0
                ? participantService.GetStudentActivity( classId, currentPerson.Id, classActivityId )
                : activityCompletionService.Queryable()
                    .Include( a => a.LearningClassActivity )
                    .Include( a => a.Student )
                    .FirstOrDefault( a => a.Id == completionId && a.Student.PersonId == currentPerson.Id );

            if ( completion == null )
            {
                return ActionBadRequest( $"No {LearningClassActivityCompletion.FriendlyTypeName} was found." );
            }

            // Make sure the activity belongs to this class and is currently
            // available to the student, the same way the workspace shows it.
            var learningClassActivityIdKey = completion.LearningClassActivity?.IdKey;
            var isActivityAvailable = completion.LearningClassActivity?.LearningClassId == classId
                && GetStudentActivities( currentPerson, classId, includeComponentConfiguration: false )
                    .Any( a => a.LearningClassActivityIdKey == learningClassActivityIdKey && a.IsAvailable );

            if ( !isActivityAvailable )
            {
                return ActionBadRequest( $"No {LearningClassActivityCompletion.FriendlyTypeName} was found." );
            }

            var binaryFileId = activityCompletionBag.BinaryFile.GetEntityId<BinaryFile>( RockContext );

            /*
                11/30/2026 - MSE

                Once a facilitator has graded the activity the submitted file
                is locked, the same as the completion data and points below.
                Resending the same file (for example when reopening a graded
                activity and pressing Continue) is still allowed.

                Reason: A grade must stay attached to the file it was given for.
            */
            if ( completion.GradedByPersonAliasId.HasValue && binaryFileId != completion.BinaryFileId )
            {
                return ActionBadRequest( "This activity has already been graded and can no longer be changed." );
            }

            // Make sure a new file is one the student is allowed to attach.
            if ( !new BinaryFileService( RockContext ).IsUploadedBinaryFileAllowedForPerson( binaryFileId, completion.BinaryFileId, currentPerson ) )
            {
                return ActionBadRequest( "Invalid file." );
            }

            /*
                12/09/26 - JMH

                The completion owns a newly attached file so file delivery applies
                the completion's view rules. Only a Learning Management file that
                this student uploaded can be attached. Any other file, including one
                with no recorded uploader, is refused rather than linked so the
                student can't take over a file that belongs to something else.

                Reason: Every submitted file must be protected by its completion.
            */
            BinaryFile newlyAttachedFile = null;

            if ( binaryFileId.HasValue && binaryFileId != completion.BinaryFileId )
            {
                newlyAttachedFile = new BinaryFileService( RockContext ).Get( binaryFileId.Value );
                var learningFileTypeId = Rock.Web.Cache.BinaryFileTypeCache.GetId( Rock.SystemGuid.BinaryFiletype.LEARNING_MANAGEMENT_SYSTEM.AsGuid() );

                var isStudentsLearningFile = newlyAttachedFile != null
                    && newlyAttachedFile.BinaryFileTypeId == learningFileTypeId
                    && newlyAttachedFile.CreatedByPersonAlias?.PersonId == currentPerson.Id;

                if ( !isStudentsLearningFile )
                {
                    return ActionBadRequest( "Invalid file." );
                }
            }

            completion.BinaryFileId = binaryFileId;
            completion.StudentComment = activityCompletionBag.StudentComment;

            if ( binaryFileId.HasValue )
            {
                var binaryFile = new BinaryFileService( RockContext ).Get( binaryFileId.Value );
                if ( binaryFile != null )
                {
                    binaryFile.IsTemporary = false;
                }
            }

            /*
                3/4/2026 - JPH

                This public-facing block is only intended to be used by students (and not facilitators). With this in
                mind, most of the "completed"-related property values should only be set if this activity is actually
                assigned to the student, and if these values haven't already been set.

                One exception is the [IsStudentCompleted] property. This value should always be set as `true` here, as
                the student has marked their portion of the activity as complete, regardless of whether it's actually
                assigned to them vs. the facilitator.

                Reason: Ensure activity completions are properly marked as completed and on time / late.
                https://github.com/SparkDevNetwork/Rock/issues/6710
            */
            if ( completion.LearningClassActivity.AssignTo == AssignTo.Student )
            {
                // It's important that the WasCompletedOnTime is set before the
                // IsStudentCompleted bool. Activity.IsLate property uses this bit.
                if ( !completion.CompletedDateTime.HasValue )
                {
                    completion.CompletedDateTime = RockDateTime.Now;
                    completion.WasCompletedOnTime = !completion.IsLate;
                }

                if ( !completion.CompletedByPersonAliasId.HasValue )
                {
                    completion.CompletedByPersonAliasId = GetCurrentPerson()?.PrimaryAliasId;
                }
            }

            completion.IsStudentCompleted = true;
            activityCompletionBag.IsStudentCompleted = true;
            activityCompletionBag.IsCompleted = completion.IsCompleted;

            var activityComponent = LearningActivityContainer.Instance.Components.Values
                .FirstOrDefault( c => c.Value.EntityType.Id == completion.LearningClassActivity.LearningActivity.ActivityComponentId )
                .Value;

            var componentData = completion.LearningClassActivity.LearningActivity.ActivityComponentSettingsJson.FromJsonOrNull<Dictionary<string, string>>()
                ?? new Dictionary<string, string>();
            Dictionary<string, string> completionData = null;

            // Only allow student updating completion and points if this hasn't yet been graded by a facilitator.
            if ( !completion.GradedByPersonAliasId.HasValue )
            {
                completionData = activityComponent.GetCompletionData( completion,
                    activityCompletionBag.CompletionValues,
                    componentData,
                    PresentedFor.Student,
                    RockContext,
                    RequestContext )
                    ?? new Dictionary<string, string>();

                completion.ActivityComponentCompletionJson = completionData.ToJson();

                completion.PointsEarned = activityComponent.CalculatePointsEarned( completion,
                    completionData,
                    componentData,
                    completion.LearningClassActivity.Points,
                    RockContext,
                    RequestContext );
            }

            completionData = completionData
                ?? completion.ActivityComponentCompletionJson.FromJsonOrNull<Dictionary<string, string>>()
                ?? new Dictionary<string, string>();

            // Let the Activity component decide if it needs to be graded.
            completion.RequiresGrading = activityComponent.RequiresGrading( completion, completionData, componentData, RockContext, RequestContext );
            activityCompletionBag.RequiresScoring = completion.RequiresGrading;

            // Auto path: a fully auto-graded submission that scores below the threshold is reset to a
            // fresh attempt now, while the student is present. Activities that defer to a facilitator
            // take the manual path on the grading block instead.
            //
            // The GradedByPersonAliasId guard is essential: once a facilitator grades, RequiresGrading
            // also reads false, so without it a re-submission of a facilitator-graded completion would
            // auto-retake and discard the facilitator's decision. A graded completion's retake is the
            // facilitator's call alone.
            var isAutoRetakeRequired = !completion.RequiresGrading
                && !completion.GradedByPersonAliasId.HasValue
                && completion.IsScoreBelowRetakeThreshold;

            if ( isAutoRetakeRequired )
            {
                var activityName = completion.LearningClassActivity.Name;

                // An already-persisted completion must be torn down (delete + grade recompute).
                // A brand-new one is simply never saved, which leaves the activity in its
                // not-yet-completed state without persisting an attempt only to delete it.
                if ( completion.Id != 0 )
                {
                    activityCompletionService.AssignRetake( completion );
                    RockContext.SaveChanges();
                }

                // Return the activity to a fresh attempt and explain the reset rather than letting it silently blank out.
                // The returned message mirrors the "Retake Required" system communication.
                activityCompletionBag.IdKey = null;
                activityCompletionBag.IsStudentCompleted = false;
                activityCompletionBag.IsCompleted = false;
                activityCompletionBag.CompletedDate = null;
                activityCompletionBag.PointsEarned = null;
                activityCompletionBag.RequiresScoring = false;
                activityCompletionBag.GradeName = null;
                activityCompletionBag.GradeColor = null;
                activityCompletionBag.CompletionValues = activityComponent.GetCompletionValues( completion,
                    new Dictionary<string, string>(),
                    componentData,
                    PresentedFor.Student,
                    RockContext,
                    RequestContext );
                activityCompletionBag.IsRetakeAssigned = true;
                activityCompletionBag.RetakeMessage = $"You did not receive a passing grade on {activityName}. A retake has been assigned. Please complete the activity again to receive credit.";

                return ActionOk( activityCompletionBag );
            }
            else
            {
                // Reset these values in case the student is re-submitting a completion.
                activityCompletionBag.IsRetakeAssigned = false;
                activityCompletionBag.RetakeMessage = null;
            }

            if ( completion.Id == 0 )
            {
                activityCompletionService.Add( completion );
            }

            RockContext.WrapTransaction( () =>
            {
                RockContext.SaveChanges();

                // A new completion only has an Id after the first save.
                if ( newlyAttachedFile != null )
                {
                    newlyAttachedFile.ParentEntityTypeId = completion.TypeId;
                    newlyAttachedFile.ParentEntityId = completion.Id;
                    RockContext.SaveChanges();
                }
            } );

            var scales = new LearningClassService( RockContext )
                .GetClassScales( classId )
                .ToList()
                .OrderByDescending( s => s.ThresholdPercentage );

            activityCompletionBag.IdKey = completion.IdKey;
            activityCompletionBag.CompletedDate = completion.CompletedDateTime;
            activityCompletionBag.WasCompletedOnTime = completion.WasCompletedOnTime;

            var grade = completion.GetGrade( scales );
            if ( grade != null )
            {
                activityCompletionBag.GradeName = grade.Name;
                activityCompletionBag.GradeColor = grade.HighlightColor;
            }

            // Update the bag so the student can see the results.
            activityCompletionBag.CompletionValues = activityComponent.GetCompletionValues( completion,
                completionData,
                componentData,
                PresentedFor.Student,
                RockContext,
                RequestContext );

            return ActionOk( activityCompletionBag );
        }

        [BlockAction]
        public BlockActionResult UpdateCommunicationPreference( CommunicationType communicationType, string learningClassIdKey )
        {
            var currentPerson = GetCurrentPerson();
            var learningClassService = new LearningClassService( RockContext );
            var learningClass = learningClassService.Get( learningClassIdKey );

            if ( learningClass == null )
            {
                return ActionBadRequest( "Could not find the specified Class" );
            }

            var learningParticipants = learningClass.LearningParticipants.Where( l => l.PersonId == currentPerson.Id ).ToList();

            foreach ( var participant in learningParticipants )
            {
                participant.CommunicationPreference = communicationType;
            }

            RockContext.SaveChanges();
            return ActionOk();
        }

        /// <summary>
        /// Gets the activity configuration for an activity that has become available to the current person.
        /// </summary>
        /// <param name="learningClassActivityIdKey">The hashed identifier of the <see cref="LearningClassActivity"/>.</param>
        /// <returns>The activity configuration as presented to a student.</returns>
        [BlockAction]
        public BlockActionResult GetActivityConfiguration( string learningClassActivityIdKey )
        {
            var classId = RequestContext.PageParameterAsId( PageParameterKey.LearningClassId );
            var currentPerson = GetCurrentPerson();

            if ( currentPerson == null )
            {
                return ActionBadRequest( "You must be logged in to view activities." );
            }

            if ( classId == 0 || !IsPersonEnrolled( currentPerson, classId ) )
            {
                return ActionBadRequest( "You must be enrolled to view the class workspace." );
            }

            if ( HasPersonLostClassAccess( currentPerson, classId ) )
            {
                return ActionBadRequest( "This class has ended and is no longer available for viewing." );
            }

            var isActivityAvailable = GetStudentActivities( currentPerson, classId, includeComponentConfiguration: false )
                .Any( a => a.LearningClassActivityIdKey == learningClassActivityIdKey && a.IsAvailable );

            if ( !isActivityAvailable )
            {
                return ActionBadRequest( $"No {LearningClassActivity.FriendlyTypeName} was found." );
            }

            var classActivityId = IdHasher.Instance.GetId( learningClassActivityIdKey ).ToIntSafe();
            var classActivity = new LearningClassActivityService( RockContext ).Queryable()
                .Include( a => a.LearningActivity )
                .FirstOrDefault( a => a.Id == classActivityId && a.LearningClassId == classId );

            if ( classActivity == null )
            {
                return ActionBadRequest( $"No {LearningClassActivity.FriendlyTypeName} was found." );
            }

            var activityComponent = LearningActivityContainer.Instance.Components.Values
                .FirstOrDefault( c => c.Value.EntityType.Id == classActivity.LearningActivity.ActivityComponentId )
                .Value;

            return ActionOk( GetComponentConfiguration( classActivity, activityComponent ) );
        }

        #endregion

    }
}