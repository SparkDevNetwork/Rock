#if REVIEW_NETFRAMEWORK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Blocks;
using Rock.Blocks.Types.Mobile.Finance;
using Rock.Common.Mobile.Blocks.Finance.Giving;
using Rock.Model;
using Rock.Tests.Shared;
using Rock.Tests.Shared.TestFramework;
using Rock.Web.Cache;

namespace Rock.Tests.Blocks.Mobile.Finance
{
    [TestClass]
    public class GivingTests
    {
        [TestMethod]
        public void UpdateScheduledTransaction_KeepsOriginalSignatureAndSingleBlockAction()
        {
            var methods = typeof( Giving ).GetMethods()
                .Where( method => method.Name == nameof( Giving.UpdateScheduledTransaction ) )
                .ToList();

            Assert.IsNotNull( typeof( Giving ).GetMethod(
                nameof( Giving.UpdateScheduledTransaction ), new[] { typeof( UpdateScheduledTransactionBag ) } ) );

            var action = methods.Single( method => method.GetCustomAttribute<BlockActionAttribute>() != null );
            var campus = action.GetParameters()[1];
            Assert.AreEqual( "campusId", campus.Name );
            Assert.IsTrue( campus.IsOptional );
        }

        [TestMethod]
        public void ResolveScheduledTransactionAccountAmounts_LegacySplitEdit_RetainsCampusChildren()
        {
            using ( CreateRockApp() )
            {
                var amounts = Giving.ResolveScheduledTransactionAccountAmounts(
                    new List<AccountAmountSelectionBag> { Selection( 1, 60 ), Selection( 5, 30 ) },
                    new[] { Detail( 2, 50 ), Detail( 7, 30 ) },
                    null,
                    true );

                CollectionAssert.AreEquivalent( new[] { 2, 7 }, amounts.Keys );
                Assert.AreEqual( 60m, amounts[2] );
                Assert.AreEqual( 30m, amounts[7] );
            }
        }

        [TestMethod]
        public void ResolveScheduledTransactionAccountAmounts_ChangedFund_UsesExistingCampus()
        {
            using ( CreateRockApp() )
            {
                var amounts = Giving.ResolveScheduledTransactionAccountAmounts(
                    new List<AccountAmountSelectionBag> { Selection( 5, 50 ) },
                    new[] { Detail( 2, 50 ) },
                    null,
                    true );

                CollectionAssert.AreEquivalent( new[] { 6 }, amounts.Keys );
                Assert.AreEqual( 50m, amounts[6] );
            }
        }

        [TestMethod]
        [DataRow( 10, 2 )]
        [DataRow( 20, 3 )]
        [DataRow( 30, 1 )]
        public void ResolveScheduledTransactionAccountAmounts_SelectedCampus_UsesActiveMatchingChildOrParent( int campusId, int expectedAccountId )
        {
            using ( CreateRockApp() )
            {
                var amounts = Giving.ResolveScheduledTransactionAccountAmounts(
                    new List<AccountAmountSelectionBag> { Selection( 1, 30 ), Selection( 8, 20 ) },
                    new[] { Detail( 2, 30 ), Detail( 8, 20 ) },
                    CampusCache.Get( campusId ),
                    true );

                CollectionAssert.AreEquivalent( new[] { expectedAccountId, 8 }, amounts.Keys );
            }
        }

        [TestMethod]
        public void ResolveScheduledTransactionAccountAmounts_ExistingParentAndExplicitChild_KeepTheirAccountIds()
        {
            using ( CreateRockApp() )
            {
                var amounts = Giving.ResolveScheduledTransactionAccountAmounts(
                    new List<AccountAmountSelectionBag>
                    {
                        new AccountAmountSelectionBag { AccountId = FinancialAccountCache.Get( 1 ).IdKey, Amount = 40 },
                        new AccountAmountSelectionBag { AccountId = FinancialAccountCache.Get( 3 ).Guid.ToString(), Amount = 10 }
                    },
                    new[] { Detail( 1, 40 ), Detail( 2, 10 ) },
                    null,
                    false );

                CollectionAssert.AreEquivalent( new[] { 1, 3 }, amounts.Keys );
            }
        }

        [TestMethod]
        public void ResolveScheduledTransactionAccountAmounts_NoCampusForNewFund_UsesParent()
        {
            using ( CreateRockApp() )
            {
                var amounts = Giving.ResolveScheduledTransactionAccountAmounts(
                    new List<AccountAmountSelectionBag> { Selection( 5, 50 ) },
                    new[] { Detail( 1, 50 ) },
                    null,
                    true );

                CollectionAssert.AreEquivalent( new[] { 5 }, amounts.Keys );
            }
        }

        [TestMethod]
        public void ResolveScheduledTransactionAccountAmounts_ParentAndChildResolveToSameAccount_SumsAmounts()
        {
            using ( CreateRockApp() )
            {
                var amounts = Giving.ResolveScheduledTransactionAccountAmounts(
                    new List<AccountAmountSelectionBag> { Selection( 1, 30 ), Selection( 2, 20 ) },
                    new[] { Detail( 2, 50 ) },
                    CampusCache.Get( 10 ),
                    true );

                CollectionAssert.AreEquivalent( new[] { 2 }, amounts.Keys );
                Assert.AreEqual( 50m, amounts[2] );
            }
        }

        [TestMethod]
        public void ResolveScheduledTransactionAccountAmounts_AmbiguousLegacyParent_RequiresSpecificAccountOrCampus()
        {
            using ( CreateRockApp() )
            {
                var amounts = Giving.ResolveScheduledTransactionAccountAmounts(
                    new List<AccountAmountSelectionBag> { Selection( 1, 50 ) },
                    new[] { Detail( 2, 30 ), Detail( 3, 20 ) },
                    null,
                    true );

                Assert.IsNull( amounts );
            }
        }

        private static TestHelper.RockAppScope CreateRockApp()
        {
            var context = MockDatabaseHelper.CreateRockContextMock();
            context.Object.Set<Campus>().Add( new Campus { Id = 10, Guid = Guid.NewGuid(), Name = "North" } );
            context.Object.Set<Campus>().Add( new Campus { Id = 20, Guid = Guid.NewGuid(), Name = "South" } );
            context.Object.Set<Campus>().Add( new Campus { Id = 30, Guid = Guid.NewGuid(), Name = "West" } );
            context.Object.Set<FinancialAccount>().AddRange( new[]
            {
                Account( 1, matchCampus: true ),
                Account( 2, parentId: 1, campusId: 10 ),
                Account( 3, parentId: 1, campusId: 20 ),
                Account( 4, parentId: 1, campusId: 30, isActive: false ),
                Account( 5, matchCampus: true ),
                Account( 6, parentId: 5, campusId: 10 ),
                Account( 7, parentId: 5, campusId: 20 ),
                Account( 8 ),
                Account( 9, parentId: 8, campusId: 10 )
            } );

            return TestHelper.CreateScopedRockApp( services => services.AddSingleton( MockDatabaseHelper.CreateRockContextFactory( context ) ) );
        }

        private static FinancialAccount Account( int id, int? parentId = null, int? campusId = null, bool matchCampus = false, bool isActive = true )
        {
            return new FinancialAccount
            {
                Id = id,
                Guid = Guid.NewGuid(),
                ParentAccountId = parentId,
                CampusId = campusId,
                UsesCampusChildAccounts = matchCampus,
                IsActive = isActive
            };
        }

        private static FinancialScheduledTransactionDetail Detail( int accountId, decimal amount )
        {
            return new FinancialScheduledTransactionDetail { AccountId = accountId, Amount = amount };
        }

        private static AccountAmountSelectionBag Selection( int accountId, decimal amount )
        {
            return new AccountAmountSelectionBag { AccountId = accountId.ToString(), Amount = amount };
        }
    }
}
#endif
