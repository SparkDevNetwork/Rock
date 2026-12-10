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
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;

using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Lms;
using Rock.Security;

namespace Rock.Model
{
    public partial class LearningClassActivityCompletion
    {
        /// <summary>
        /// Gets the grade as a percentage for the student <see cref="LearningClassActivityCompletion">Activity</see>.
        /// If no points are configured or <see cref="LearningClassActivity" /> is null then 100 is returned.
        /// </summary>
        [NotMapped]
        public decimal? GradePercent
        {
            get
            {
                if ( !PointsEarned.HasValue )
                {
                    return null;
                }

                if ( LearningClassActivity == null || LearningClassActivity.Points <= 0 )
                {
                    return 100;
                }

                return Math.Round( PointsEarned.Value * 100.0m / LearningClassActivity.Points, 3 );
            }
        }

        /// <summary>
        /// Gets the grade text for the activity.
        /// </summary>
        /// <param name="scales">
        ///     The list of <see cref="LearningGradingSystemScale">Scales</see> for the Activity.
        ///     Assumes the scales are ordered by ThresholdPercentage descending so the first match can be taken.
        /// </param>
        /// <param name="decimalPlaces">The number of decimal places to round to.</param>
        /// <returns>A string representing the text for the percentage and earned grade.</returns>
        public string GetGradeText( IEnumerable<LearningGradingSystemScale> scales = null, int decimalPlaces = 0 )
        {
            if ( !IsCompleted )
            {
                // If incomplete return an empty string.
                return string.Empty;
            }

            var grade = GetGrade( scales );

            if ( !GradePercent.HasValue )
            {
                return grade?.Name.Length > 0
                    ? grade.Name
                    : string.Empty;
            }

            var percent = Math.Round( GradePercent.Value, decimalPlaces );
            var percentString = decimalPlaces == 0
                ? percent.ToIntSafe().ToString()
                : percent.ToString();

            return grade?.Name.Length > 0 ? $"{grade?.Name} ({percentString}%)" : $"{percentString}%";
        }

        /// <summary>
        /// Gets the <see cref="LearningGradingSystemScale"/> for the student <see cref="LearningClassActivityCompletion">Activity</see>.
        /// </summary>
        /// <param name="scales">
        ///     The list of <see cref="LearningGradingSystemScale">Scales</see> for the Activity.
        ///     Assumes the scales are ordered by ThresholdPercentage descending so the first match can be taken.
        ///     If none are provided the navigation property is used to get them.
        /// </param>
        /// <returns>A string representing the text for the percentage and earned grade.</returns>
        public LearningGradingSystemScale GetGrade( IEnumerable<LearningGradingSystemScale> scales = null )
        {
            if ( scales == null )
            {
                scales = Student?.LearningClass?.LearningGradingSystem?.LearningGradingSystemScales.OrderByDescending( s => s.ThresholdPercentage );
            }

            if ( scales == null )
            {
                return null;
            }

            var gradePercent = GradePercent;
            return scales.FirstOrDefault( s => gradePercent >= s.ThresholdPercentage );
        }

        /// <summary>
        /// Determines if the individual was given an extension on the activity <see cref="DueDate"/>.
        /// </summary>
        [NotAudited]
        public bool HadExtension => LearningClassActivity?.DueDateCalculated != null && DueDate.HasValue && DueDate.Value.Date != LearningClassActivity.DueDateCalculated.Value.Date;

        /// <summary>
        /// Determine if the activity has a student comment.
        /// </summary>
        [NotAudited]
        public bool HasStudentComment
        {
            get
            {
                return StudentComment.IsNotNullOrWhiteSpace();
            }
        }

        /// <summary>
        /// Determine if the activity has a facilitator comment.
        /// </summary>
        [NotAudited]
        public bool HasFacilitatorComment
        {
            get
            {
                return FacilitatorComment.IsNotNullOrWhiteSpace();
            }
        }

        /// <summary>
        /// Gets whether the assigned party (student or facilitator) has completed the activity.
        /// </summary>
        public bool IsCompleted =>
            ( IsStudentCompleted && LearningClassActivity?.AssignTo == AssignTo.Student )
            || ( IsFacilitatorCompleted && LearningClassActivity?.AssignTo == AssignTo.Facilitator );

        /// <summary>
        /// Determines if the activity was completed late or is currently incomplete and late.
        /// </summary>
        [NotAudited]
        public bool IsLate
        {
            get
            {
                // If this is not student assigned or has no due date it can't be late.
                if ( LearningClassActivity.AssignTo != AssignTo.Student || !DueDate.HasValue )
                {
                    return false;
                }

                // If the student completed it, but was late.
                if ( IsStudentCompleted && !WasCompletedOnTime )
                {
                    return true;
                }

                // If the student hasn't completed it yet and the due date is in the past.
                if ( !IsStudentCompleted )
                {
                    // We don't allow setting the time portion
                    // so compare as a Date (excluding time).
                    return DueDate.Value.Date < RockDateTime.Today.Date;
                }

                return false;
            }
        }

        /// <summary>
        /// The activity has points, is assigned to the facilitator and hasn't been completed.
        /// </summary>
        [NotAudited]
        public bool RequiresFacilitatorCompletion
        {
            get
            {
                return LearningClassActivity.Points > 0
                    && LearningClassActivity.AssignTo == AssignTo.Facilitator
                    && !IsFacilitatorCompleted;
            }
        }

        /// <summary>
        /// Determines whether the earned score is below the activity's configured Retake Threshold.
        /// A null threshold (retakes disabled) or an as-yet-unscored completion returns false, so a
        /// retake is never warranted until there is a final score to compare.
        /// </summary>
        [NotAudited]
        internal bool IsScoreBelowRetakeThreshold =>
            LearningClassActivity?.RetakeThreshold != null
            && PointsEarned.HasValue
            && PointsEarned.Value < LearningClassActivity.RetakeThreshold.Value;

        /// <summary>
        /// Gets the parent authority.
        /// </summary>
        /// <value>
        /// The parent authority.
        /// </value>
        [NotMapped]
        public override Security.ISecured ParentAuthority
        {
            get
            {
                if ( this.LearningClassActivity?.Id > 0 )
                {
                    return this.LearningClassActivity;
                }
                else
                {
                    return this.LearningClassActivityId > 0 ?
                        new LearningClassActivityService( RockApp.Current.CreateRockContext() ).Get( this.LearningClassActivityId ) :
                        base.ParentAuthority;
                }
            }
        }

        /// <inheritdoc/>
        public override bool IsAuthorized( string action, Rock.Model.Person person )
        {
            if ( action != Authorization.VIEW )
            {
                return ParentAuthority.IsAuthorized( action, person );
            }

            /*
                12/09/26 - JMH

                A completion holds a student's own work, including any file they
                submitted, and file delivery checks this VIEW rule for that file.
                Viewing the class is not enough: only the student, facilitators
                (granted every action by the class) and people who can view grades
                or edit the class may view it.

                Reason: Student submissions must not be visible to everyone who can view the class.
            */
            if ( person == null )
            {
                return false;
            }

            var canViewClassGrades = ParentAuthority.IsAuthorized( Authorization.VIEW_GRADES, person )
                || ParentAuthority.IsAuthorized( Authorization.EDIT, person );

            if ( canViewClassGrades )
            {
                return true;
            }

            using ( var rockContext = new RockContext() )
            {
                return new LearningParticipantService( rockContext )
                    .Queryable()
                    .Any( p => p.Id == StudentId && p.PersonId == person.Id );
            }
        }
    }
}
