<%@ Page Language="C#" MasterPageFile="Site.Master" AutoEventWireup="true" Inherits="Rock.Web.UI.RockPage" %>
<%-- Copyright by the Spark Development Network; Licensed under the Rock Community License --%>

<asp:Content ID="ctMain" ContentPlaceHolderID="main" runat="server">
    <main class="chat-login">
        <div class="chat-login-card">
            <% if ( Site.SiteLogoBinaryFileId.HasValue ) { %>
                <img class="chat-login-logo" alt="" src="<%: ResolveRockUrl( "~/GetImage.ashx?id=" + Site.SiteLogoBinaryFileId ) %>" />
            <% } %>
            <Rock:Zone Name="Main" runat="server" />
        </div>
    </main>
</asp:Content>
