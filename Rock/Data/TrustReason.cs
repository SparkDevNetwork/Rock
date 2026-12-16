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
using Rock.Attribute;

namespace Rock.Data
{
    /// <summary>
    /// The reason system code vouches for an entity it is about to save. See
    /// <see cref="DbContext.MarkTrusted(IEntity, TrustReason)"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    ///     <strong>This is an internal API</strong> that supports the Rock
    ///     infrastructure and not subject to the same compatibility standards
    ///     as public APIs. It may be changed or removed without notice in any
    ///     release and should therefore not be directly used in any plug-ins.
    /// </para>
    /// <para>
    ///     Trusting an entity is a security grant, so this list is meant to
    ///     stay small. Adding a reason, or using one in a new place, needs a
    ///     security review. Each save guard decides which reasons it accepts.
    /// </para>
    /// <para>
    ///     The checks a guard makes for a reason only catch mistakes in the
    ///     calling code. They do not protect against misuse by it.
    /// </para>
    /// <para>
    ///     This is not in the Rock.Enums project because
    ///     <see cref="RockInternalAttribute"/> is not available there. If this
    ///     is ever made fully public for plug-ins to use, move it to the
    ///     Rock.Enums project first.
    /// </para>
    /// </remarks>
    [RockInternal( "17.14", true )]
    public enum TrustReason
    {
        /// <summary>
        /// The values are written in compiled code, such as a block setting
        /// declared with a field attribute. The guard verifies only that the
        /// guarded values have not changed since the entity was marked. Never
        /// use this for anything a person supplied.
        /// </summary>
        CompiledCode = 0,

        /// <summary>
        /// The values are an exact copy of an entity that is already saved.
        /// The guard verifies that the guarded values have not changed since
        /// the entity was marked, and that they match the saved source entity.
        /// Use this only for a copy that is saved right away, without giving a
        /// person a chance to edit it first.
        /// </summary>
        VerbatimCopy = 1
    }
}
