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

import { mount } from "@vue/test-utils";
import RegistrantAttributeField from "../../src/Event/RegistrationEntry/registrantAttributeField.partial.obs";
import { RegistrationFieldSource } from "@Obsidian/Enums/Event/registrationFieldSource";
import { ComparisonType } from "@Obsidian/Enums/Reporting/comparisonType";
import { FilterExpressionType } from "@Obsidian/Enums/Reporting/filterExpressionType";
import { RegistrationEntryFormFieldBag } from "@Obsidian/ViewModels/Blocks/Event/RegistrationEntry/registrationEntryFormFieldBag";
import { RegistrationEntryVisibilityBag } from "@Obsidian/ViewModels/Blocks/Event/RegistrationEntry/registrationEntryVisibilityBag";

/**
 * Builds a field with no attribute. When the field is visible it renders
 * the "Could not resolve attribute field" notice, which lets the test see
 * whether the field is shown without registering any field types.
 */
function getField(visibilityRuleType: FilterExpressionType, visibilityRules: RegistrationEntryVisibilityBag[]): RegistrationEntryFormFieldBag {
    return {
        guid: "4c1f7ad2-1b36-4f0e-9a4d-6f3a8a0d7221",
        fieldSource: RegistrationFieldSource.RegistrantAttribute,
        personFieldType: 0,
        isRequired: false,
        attribute: null,
        visibilityRuleType,
        visibilityRules,
        preHtml: "",
        postHtml: "",
        showOnWaitList: false,
        isSharedValue: false,
        isLockedIfValuesExist: false
    };
}

function isFieldShown(field: RegistrationEntryFormFieldBag): boolean {
    const instance = mount(RegistrantAttributeField, {
        props: {
            field,
            fieldValues: {},
            formFields: [field]
        }
    });

    return instance.text().includes("Could not resolve attribute field");
}

describe("Issue 7221", () => {
    test.each([
        ["All", FilterExpressionType.GroupAll],
        ["All False", FilterExpressionType.GroupAllFalse],
        ["Any", FilterExpressionType.GroupAny],
        ["Any False", FilterExpressionType.GroupAnyFalse]
    ])("Field with no visibility rules is shown when set to %s", (_name, visibilityRuleType) => {
        expect(isFieldShown(getField(visibilityRuleType, []))).toBe(true);
    });

    test("Field set to Any is still hidden when it has a rule that is not met", () => {
        const rule: RegistrationEntryVisibilityBag = {
            comparedToRegistrationTemplateFormFieldGuid: "00000000-0000-0000-0000-000000000000",
            comparisonValue: {
                comparisonType: ComparisonType.EqualTo,
                value: "Yes"
            }
        };

        expect(isFieldShown(getField(FilterExpressionType.GroupAny, [rule]))).toBe(false);
    });
});
